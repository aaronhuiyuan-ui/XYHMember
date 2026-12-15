using ClosedXML.Excel;
using Oracle.ManagedDataAccess.Client;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Mvc;
using XYHMember.Context;

namespace XYHMember.Controllers
{
    [AuthFilter]
    public class MedicalTechController : Controller
    {
        private XYHDbContext db = new XYHDbContext();

        // GET: /MedicalTech/Index
        public ActionResult Index()
        {
            return View();
        }

        /// <summary>
        /// 查询 HIS 已收费的诊疗项目，关联登记状态
        /// </summary>
        [HttpGet]
        public ActionResult GetQuery(string name, string bdate, string edate)
        {
            try
            {
                var result = QueryChargeItems(name, bdate, edate);
                return Json(result, JsonRequestBehavior.AllowGet);
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message }, JsonRequestBehavior.AllowGet);
            }
        }

        /// <summary>
        /// 查询 HIS 已收费的诊疗项目（含登记/执行汇总），供页面查询与导出复用
        /// </summary>
        private List<MedicalTechChargeItem> QueryChargeItems(string name, string bdate, string edate)
        {
            if (string.IsNullOrEmpty(bdate))
                bdate = DateTime.Today.ToString("yyyy-MM-dd");
            if (string.IsNullOrEmpty(edate))
                edate = DateTime.Today.ToString("yyyy-MM-dd");

            // 分摊原始值本身带小数，逐行取整后相加会和单据总额差几分钱，统一用最大余数法平衡（见 MoneyAllocationSql）
            var 实收平衡 = MoneyAllocationSql.Balanced("sh.实收原始", "a.结帐ID", "b.金额 DESC, b.处方ID, b.项目ID", 2);
            var 已执行平衡 = MoneyAllocationSql.Balanced("ex.已执行原始", "t.结帐ID", "t.金额 DESC, t.处方ID, t.项目ID", 2);

            var sql = $@"WITH 支付汇总 AS (
                    SELECT 结帐ID, CAST(SUM(支付金额) AS DECIMAL(28,10)) AS 实收金额
                    FROM fghis5..门诊_收费支付表
                    WHERE 支付方式 != '6'
                    GROUP BY 结帐ID
                ),
                执行汇总 AS (
                    SELECT 登记ID, COUNT(*) AS 已执行次数
                    FROM fghis5..医技执行记录表
                    WHERE delete_flag = 'f'
                    GROUP BY 登记ID
                ),
                执行人汇总 AS (
                    SELECT e.登记ID,
                           STUFF((SELECT DISTINCT ';' + e2.执行人姓名
                                  FROM fghis5..医技执行记录表 e2
                                  WHERE e2.登记ID = e.登记ID AND e2.delete_flag = 'f'
                                  FOR XML PATH('')), 1, 1, '') AS 执行人
                    FROM fghis5..医技执行记录表 e
                    WHERE e.delete_flag = 'f'
                    GROUP BY e.登记ID
                )
                SELECT u.*,
                       -- 未执行金额 = 实收金额 - 已执行金额，保证逐行相加严格等于实收金额
                       CAST(u.实收金额 - u.已执行金额 AS DECIMAL(28,2)) AS 未执行金额
                FROM (
                    -- 已执行金额：该行实收金额 × 已执行次数/总次数，并按单平衡到分。
                    -- 平衡用的窗口函数必须待在 FROM 是整张结果集这一层，放进 APPLY 里只会看到当前一行
                    SELECT t.*, CAST({已执行平衡} AS DECIMAL(28,2)) AS 已执行金额
                    FROM (
                SELECT a.结帐ID, a.门诊号, a.姓名, b.就诊ID, b.处方ID,
                       -- 开单医生/开单时间：取处方开方时的医生与时间（收费时间之前）
                       ISNULL(d.医生姓名, '') AS 开单医生,
                       CASE WHEN LEN(LTRIM(RTRIM(k.开方日期))) = 8 AND LEN(LTRIM(RTRIM(k.开方时间))) = 6
                            THEN LEFT(k.开方日期, 4) + '-' + SUBSTRING(k.开方日期, 5, 2) + '-' + SUBSTRING(k.开方日期, 7, 2)
                                 + ' ' + LEFT(k.开方时间, 2) + ':' + SUBSTRING(k.开方时间, 3, 2)
                            ELSE '' END AS 开单时间,
                       CONVERT(varchar, b.日期, 23) AS 日期,
                       CONVERT(varchar, b.时间, 8) AS 时间,
                       b.套餐名称, b.项目ID, b.项目名称, b.单价, b.数量, b.金额,
                       -- 实收金额：各项目按金额占比分摊整单实收，余额按最大余数法平衡到分
                       {实收平衡} AS 实收金额,
                       -- 执行人：有实际执行记录→显示实际执行人；否则显示登记默认执行人
                       CASE WHEN pe.登记ID IS NOT NULL
                            THEN ISNULL(pe.执行人, ISNULL(r.执行人姓名, ''))
                            ELSE ISNULL(r.执行人姓名, '') END AS 执行人,
                       -- 提成金额：直接取登记时存档的金额。登记与执行页、执行记录页、执行历史共用这一个口径；
                       -- 未登记的项目不计提成
                       ISNULL(r.提成金额, 0) AS 提成金额,
                       r.登记ID, r.总次数,
                       -- 整单默认执行人（登记时指定；未登记/旧数据为空）
                       r.执行人工号 AS 默认执行人工号, r.执行人姓名 AS 默认执行人姓名, r.执行人岗位 AS 默认执行人岗位,
                       ISNULL(e.已执行次数, 0) AS 已执行次数,
                       -- 结束状态：人工置的，结束后不再允许执行
                       ISNULL(r.是否结束, 'f') AS 是否结束,
                       -- 来源：病人基本信息表的 信息来源，TJ 显示为「体检」，空值显示为「其他」
                       CASE WHEN pt.信息来源 = 'TJ' THEN '体检'
                            WHEN ISNULL(LTRIM(RTRIM(pt.信息来源)), '') = '' THEN '其他'
                            ELSE pt.信息来源 END AS 来源
                FROM fghis5..门诊_收费发票表 a
                JOIN fghis5..门诊_收费明细表 b ON a.结帐ID = b.结帐ID
                LEFT JOIN fghis5..系统_病人基本信息表 pt ON pt.门诊号 = a.门诊号
                LEFT JOIN fghis5..医生_处方流水帐 k ON k.处方ID = b.处方ID
                LEFT JOIN fghis5..系统_医生信息表 d ON d.医生ID = k.医生ID
                LEFT JOIN fghis5..医技登记表 r ON r.流水号 = CAST(a.结帐ID AS NVARCHAR) + '_' + CAST(b.处方ID AS NVARCHAR)
                    AND r.项目名称 = b.项目名称
                LEFT JOIN 支付汇总 p ON p.结帐ID = a.结帐ID
                LEFT JOIN 执行汇总 e ON e.登记ID = r.登记ID
                LEFT JOIN 执行人汇总 pe ON pe.登记ID = r.登记ID
                -- 分摊原始值先起短别名，平衡表达式里要多次引用
                CROSS APPLY (SELECT ISNULL(p.实收金额 * b.金额 / NULLIF(a.总金额, 0), 0) AS 实收原始) sh
                WHERE a.发票状态 = '2'
                  AND b.项目类别 IN (6, 59)
                  AND b.日期 BETWEEN @bdate AND @edate
                  AND (@name = '' OR a.姓名 LIKE '%' + @name + '%' OR b.项目名称 LIKE '%' + @name + '%'
                       OR b.套餐名称 LIKE '%' + @name + '%')
                ) t
                CROSS APPLY (SELECT CASE WHEN t.登记ID IS NOT NULL AND ISNULL(t.总次数, 0) > 0
                                         THEN t.实收金额 * ISNULL(t.已执行次数, 0) / t.总次数
                                         ELSE 0 END AS 已执行原始) ex
                ) u
                ORDER BY u.日期 DESC, u.时间 DESC, u.套餐名称";

            return db.Database.SqlQuery<MedicalTechChargeItem>(sql,
                new SqlParameter("@name", (name ?? "").Trim()),
                new SqlParameter("@bdate", QueryHelper.ParseDate(bdate)),
                new SqlParameter("@edate", QueryHelper.ParseDate(edate))).ToList();
        }

        /// <summary>
        /// 导出医技登记与执行（含执行明细，一对多：主行 + 明细子行）
        /// POST /MedicalTech/ExportToExcel
        /// </summary>
        [HttpPost]
        public ActionResult ExportToExcel(string bdate, string edate, string name, string 项目名称, string 状态)
        {
            try
            {
                var items = QueryChargeItems(name, bdate, edate);

                // 应用表头筛选（与页面筛选一致）
                if (!string.IsNullOrEmpty(项目名称))
                    items = items.Where(i => i.项目名称 == 项目名称).ToList();
                if (!string.IsNullOrEmpty(状态))
                    items = items.Where(i => GetStatus(i) == 状态).ToList();

                // 批量取执行明细（一次性查所有已登记项）
                var regIds = items.Where(i => i.登记ID.HasValue).Select(i => i.登记ID.Value).Distinct().ToList();
                var execMap = new Dictionary<int, List<MedicalTechExecution>>();
                if (regIds.Count > 0)
                {
                    var idList = string.Join(",", regIds);
                    var execSql = @"SELECT 执行ID, 登记ID, 本次次数, 执行时间, 执行人工号, 执行人姓名, 岗位, 备注, delete_flag
                                    FROM fghis5..医技执行记录表
                                    WHERE delete_flag = 'f' AND 登记ID IN (" + idList + @")
                                    ORDER BY 登记ID, 本次次数";
                    var execs = db.Database.SqlQuery<MedicalTechExecution>(execSql).ToList();
                    execMap = execs.GroupBy(e => e.登记ID).ToDictionary(g => g.Key, g => g.ToList());
                }

                // 表头：主列18 + 执行明细列6
                var headers = new List<string>
                {
                    "来源", "门诊号", "开单医生", "开单时间", "姓名", "套餐名称", "项目ID", "项目名称", "数量", "项目金额", "实收金额", "收费日期",
                    "状态", "执行进度", "已执行金额", "未执行金额", "执行人", "操作人员提成",
                    "执行次数", "执行时间", "执行人工号", "执行人姓名", "岗位", "备注"
                };
                int mainCols = 18;

                // 金额列写原始值 + 固定显示格式：逐行四舍五入再求和会和页面合计差几分钱
                var fmt2Cols = new[] { "项目金额", "实收金额", "已执行金额", "未执行金额" };
                var fmt4Cols = new[] { "操作人员提成" };
                var colFormats = headers
                    .Select(h => fmt2Cols.Contains(h) ? "0.00" : (fmt4Cols.Contains(h) ? "0.0000" : null))
                    .ToList();

                var rows = new List<List<string>>();
                decimal sum项目金额 = 0m, sum实收金额 = 0m, sum已执行金额 = 0m, sum未执行金额 = 0m, sum提成金额 = 0m;
                foreach (var d in items)
                {
                    var 项目金额 = d.金额 ?? 0m;
                    var 实收金额 = d.实收金额 ?? 项目金额;
                    var 已执行金额 = d.已执行金额 ?? 0m;
                    var 未执行金额 = d.未执行金额 ?? 实收金额;

                    sum项目金额 += 项目金额;
                    sum实收金额 += 实收金额;
                    sum已执行金额 += 已执行金额;
                    sum未执行金额 += 未执行金额;
                    sum提成金额 += d.提成金额 ?? 0m;

                    var progress = d.登记ID.HasValue ? (d.已执行次数 + "/" + d.总次数 + "次") : "-";

                    // 主行（补足执行明细列，保持与表头同宽 24 列）
                    var mainRow = new List<string>
                    {
                        d.来源 ?? "",
                        d.门诊号?.ToString() ?? "",
                        d.开单医生 ?? "",
                        d.开单时间 ?? "",
                        d.姓名 ?? "",
                        d.套餐名称 ?? "",
                        d.项目ID?.ToString() ?? "",
                        d.项目名称 ?? "",
                        d.数量?.ToString("G29") ?? "",
                        d.金额?.ToString() ?? "",
                        实收金额.ToString(),
                        d.日期 ?? "",
                        GetStatus(d),
                        progress,
                        已执行金额.ToString(),
                        未执行金额.ToString(),
                        d.执行人 ?? "",
                        d.提成金额?.ToString() ?? "0.0000"
                    };
                    while (mainRow.Count < headers.Count) mainRow.Add(""); // 执行次数/执行时间/执行人工号/执行人姓名/岗位/备注 留空
                    rows.Add(mainRow);

                    // 明细子行（主列留空，只填执行明细列）
                    List<MedicalTechExecution> execs;
                    if (d.登记ID.HasValue && execMap.TryGetValue(d.登记ID.Value, out execs))
                    {
                        foreach (var e in execs)
                        {
                            var subRow = new List<string>();
                            for (int i = 0; i < mainCols; i++) subRow.Add("");
                            subRow.Add("第" + e.本次次数 + "次");
                            subRow.Add(e.执行时间?.ToString("yyyy-MM-dd HH:mm") ?? "");
                            subRow.Add(e.执行人工号 ?? "");
                            subRow.Add(e.执行人姓名 ?? "");
                            subRow.Add(e.岗位 ?? "");
                            subRow.Add(e.备注 ?? "");
                            rows.Add(subRow);
                        }
                    }
                }

                if (items.Count == 0)
                    return Json(new { success = false, msg = "没有数据可导出" });

                var totalRowIdx = rows.Count;
                var totalRow = Enumerable.Repeat("", headers.Count).ToList();
                totalRow[headers.IndexOf("门诊号")] = "合计";
                totalRow[headers.IndexOf("项目金额")] = sum项目金额.ToString();
                totalRow[headers.IndexOf("实收金额")] = sum实收金额.ToString();
                totalRow[headers.IndexOf("已执行金额")] = sum已执行金额.ToString();
                totalRow[headers.IndexOf("未执行金额")] = sum未执行金额.ToString();
                totalRow[headers.IndexOf("操作人员提成")] = sum提成金额.ToString();
                rows.Add(totalRow);

                using (var workbook = new XLWorkbook())
                {
                    var ws = workbook.Worksheets.Add("Sheet1");

                    // 表头
                    for (int i = 0; i < headers.Count; i++)
                        ws.Cell(1, i + 1).Value = headers[i];
                    var hdrRange = ws.Range(1, 1, 1, headers.Count);
                    hdrRange.Style.Font.Bold = true;
                    hdrRange.Style.Font.FontColor = XLColor.White;
                    hdrRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#2E74B5");
                    hdrRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                    // 数据
                    for (int r = 0; r < rows.Count; r++)
                    {
                        var isTotal = r == totalRowIdx;
                        var isSub = !isTotal && !string.IsNullOrEmpty(rows[r][mainCols]); // 第17列非空 = 明细子行
                        for (int c = 0; c < rows[r].Count; c++)
                        {
                            var cell = ws.Cell(r + 2, c + 1);
                            var fmt = colFormats[c];
                            if (fmt != null && !string.IsNullOrEmpty(rows[r][c]))
                                ExcelValueHelper.SetNumberCellValue(cell, rows[r][c], fmt);
                            else
                                ExcelValueHelper.SetCellValue(cell, rows[r][c]);
                        }
                        if (isSub)
                        {
                            for (int c = 0; c < headers.Count; c++)
                                ws.Cell(r + 2, c + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#F2F7FB");
                        }
                        else if (isTotal)
                        {
                            for (int c = 0; c < headers.Count; c++)
                                ws.Cell(r + 2, c + 1).Style.Font.Bold = true;
                            // 提成合计按分显示，与页面一致（逐项取整相加的 0.0001 级尾差在分位上没有意义）
                            ws.Cell(r + 2, headers.IndexOf("操作人员提成") + 1).Style.NumberFormat.Format = "0.00";
                        }
                    }

                    ws.Columns().AdjustToContents();
                    using (var ms = new MemoryStream())
                    {
                        workbook.SaveAs(ms);
                        return File(ms.ToArray(),
                            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                            "医技登记与执行.xlsx");
                    }
                }
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 计算项目当前状态（与页面一致）
        /// </summary>
        private string GetStatus(MedicalTechChargeItem d)
        {
            // 已结束是人工置的终态，优先于其它一切
            if (d.是否结束 == "t") return "已结束";
            if (!d.登记ID.HasValue) return "未登记";
            return (d.已执行次数 ?? 0) < (d.总次数 ?? 0) ? "进行中" : "已完成";
        }

        /// <summary>
        /// 登记医技（新疗程）
        /// </summary>
        [HttpPost]
        public ActionResult Register(int 结帐ID, int 处方ID, int 就诊ID, string 病人姓名, int 门诊号, string 项目名称, int 总次数,
                                     string 执行人工号, string 执行人姓名, string 执行人岗位)
        {
            try
            {
                if (总次数 <= 0)
                    return Json(new { success = false, msg = "总次数必须大于0" });

                var 流水号 = 结帐ID + "_" + 处方ID;
                var 登记人工号 = GetCurrentJobNumber();

                // 整单默认执行人：未显式传则回退当前登录人（工号/姓名从登录取，岗位留空）
                执行人工号 = string.IsNullOrWhiteSpace(执行人工号) ? 登记人工号 : 执行人工号.Trim();
                执行人姓名 = string.IsNullOrWhiteSpace(执行人姓名) ? GetCurrentUserName() : 执行人姓名.Trim();
                执行人岗位 = string.IsNullOrWhiteSpace(执行人岗位) ? "" : 执行人岗位.Trim();

                // 检查是否已存在相同流水号+项目名称的记录
                var checkSql = @"SELECT COUNT(*) FROM fghis5..医技登记表
                                WHERE 流水号 = @流水号 AND 项目名称 = @项目名称";
                var exists = db.Database.SqlQuery<int>(checkSql,
                    new SqlParameter("@流水号", 流水号),
                    new SqlParameter("@项目名称", 项目名称 ?? "")
                ).FirstOrDefault() > 0;

                if (exists)
                    return Json(new { success = false, msg = "该项目已登记，请勿重复登记" });

                // 登记时即核算提成，不依赖完成状态；提成 = 实付分摊金额 × 该执行人岗位对应比例
                var 项目ID = db.Database.SqlQuery<int?>(
                    @"SELECT TOP 1 b.项目ID FROM fghis5..门诊_收费明细表 b
                      WHERE b.结帐ID = @结帐ID AND b.处方ID = @处方ID AND b.项目名称 = @项目名称",
                    new SqlParameter("@结帐ID", 结帐ID),
                    new SqlParameter("@处方ID", 处方ID),
                    new SqlParameter("@项目名称", 项目名称 ?? "")).FirstOrDefault();

                var 金额 = db.Database.SqlQuery<decimal?>(
                    @"SELECT TOP 1 b.金额 FROM fghis5..门诊_收费明细表 b
                      WHERE b.结帐ID = @结帐ID AND b.处方ID = @处方ID AND b.项目名称 = @项目名称",
                    new SqlParameter("@结帐ID", 结帐ID),
                    new SqlParameter("@处方ID", 处方ID),
                    new SqlParameter("@项目名称", 项目名称 ?? "")).FirstOrDefault();

                // 该收费单所属套餐名：登记提成按「套餐+项目」优先匹配，未配套餐(套餐名空)通用兜底
                var 套餐名 = db.Database.SqlQuery<string>(
                    @"SELECT TOP 1 LTRIM(RTRIM(b.套餐名称))
                      FROM fghis5..门诊_收费明细表 b
                      WHERE b.结帐ID = @结帐ID AND b.处方ID = @处方ID
                        AND LTRIM(RTRIM(ISNULL(b.套餐名称,''))) <> ''
                      ORDER BY b.明细序号",
                    new SqlParameter("@结帐ID", 结帐ID),
                    new SqlParameter("@处方ID", 处方ID)).FirstOrDefault();

                // 提成比例：登记已指定执行人岗位 → 必须岗位相等才命中（该岗位未配置则比例为0，不套用别的岗位）；
                // 未指定岗位 → 维持原按「项目+套餐」TOP1
                var has岗位 = 执行人岗位 != "";
                var 比例Sql = @"SELECT TOP 1 提成比例 FROM fghis5..医技项目操作人员提成表
                                WHERE 项目ID = CAST(@项目ID AS NVARCHAR(50))
                                  AND (LTRIM(RTRIM(ISNULL(套餐名称,''))) = @套餐名
                                       OR LTRIM(RTRIM(ISNULL(套餐名称,''))) = '')
                                  " + (has岗位 ? "AND LTRIM(RTRIM(ISNULL(岗位,''))) = @执行人岗位" : "") + @"
                                ORDER BY CASE WHEN LTRIM(RTRIM(ISNULL(套餐名称,''))) = @套餐名 THEN 0 ELSE 1 END";
                var 比例Params = new List<object>
                {
                    new SqlParameter("@项目ID", 项目ID.HasValue ? 项目ID.Value.ToString() : ""),
                    new SqlParameter("@套餐名", 套餐名 ?? "")
                };
                if (has岗位)
                    比例Params.Add(new SqlParameter("@执行人岗位", 执行人岗位));
                var 比例 = db.Database.SqlQuery<decimal?>(比例Sql, 比例Params.ToArray()).FirstOrDefault();

                // 提成基数：该项目占整单比例分摊。默认按实际支付（实付=现金/POS/微信/支付宝/银行卡 0/1/31/32/35，不含折扣6/储值卡4）；
                // 套餐名含"免单专用"时不按实际支付，按整单总金额计
                var 整单实付 = db.Database.SqlQuery<decimal>(
                    @"SELECT ISNULL(SUM(CASE WHEN 支付方式 IN (0,1,31,32,35) THEN 支付金额 ELSE 0 END),0)
                      FROM fghis5..门诊_收费支付表 WHERE 结帐ID = @结帐ID",
                    new SqlParameter("@结帐ID", 结帐ID)).FirstOrDefault();
                var 整单总金额 = db.Database.SqlQuery<decimal?>(
                    "SELECT 总金额 FROM fghis5..门诊_收费发票表 WHERE 结帐ID = @结帐ID",
                    new SqlParameter("@结帐ID", 结帐ID)).FirstOrDefault() ?? 0m;
                var 是否免单 = (套餐名 ?? "").IndexOf("免单专用", StringComparison.Ordinal) >= 0;
                var 分摊基数 = 是否免单 ? 整单总金额 : 整单实付;
                // 分摊不提前舍位（保留高精度），最终提成只保留 4 位，避免逐行舍入累积误差
                var 分摊实付 = 整单总金额 > 0
                    ? 分摊基数 * (金额 ?? 0m) / 整单总金额
                    : 分摊基数;
                var 提成金额 = Math.Round(分摊实付 * (比例 ?? 0) / 100m, 4, MidpointRounding.AwayFromZero);

                // 查不到比例时不要静默按 0 计——把原因带回前端，否则页面上只会看到一个莫名其妙的 0
                string 提成提示 = null;
                if (!比例.HasValue)
                    提成提示 = "项目「" + (项目名称 ?? "") + "」在套餐「" + (string.IsNullOrEmpty(套餐名) ? "(无套餐)" : 套餐名) + "」下"
                             + (has岗位 ? "未配置岗位「" + 执行人岗位 + "」的" : "未配置")
                             + "提成比例，本次提成暂记为 0，请在医技项目操作人员提成表里配置";

                var sql = @"INSERT INTO fghis5..医技登记表 (流水号, 门诊号, 就诊ID, 病人姓名, 项目名称, 总次数, 登记时间, 登记人工号, 执行人工号, 执行人姓名, 执行人岗位, 提成金额)
                            VALUES (@流水号, @门诊号, @就诊ID, @病人姓名, @项目名称, @总次数, GETDATE(), @登记人工号, @执行人工号, @执行人姓名, @执行人岗位, @提成金额);
                            SELECT CAST(SCOPE_IDENTITY() AS INT)";

                var 登记ID = db.Database.SqlQuery<int>(sql,
                    new SqlParameter("@流水号", 流水号),
                    new SqlParameter("@门诊号", 门诊号),
                    new SqlParameter("@就诊ID", 就诊ID),
                    new SqlParameter("@病人姓名", 病人姓名 ?? ""),
                    new SqlParameter("@项目名称", 项目名称 ?? ""),
                    new SqlParameter("@总次数", 总次数),
                    new SqlParameter("@登记人工号", 登记人工号 ?? ""),
                    new SqlParameter("@执行人工号", 执行人工号 ?? ""),
                    new SqlParameter("@执行人姓名", 执行人姓名 ?? ""),
                    new SqlParameter("@执行人岗位", 执行人岗位 ?? ""),
                    new SqlParameter("@提成金额", 提成金额)
                ).FirstOrDefault();

                return Json(new { success = true, msg = "登记成功", 登记ID = 登记ID, 提成提示 = 提成提示 });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 执行一次医技
        /// </summary>
        [HttpPost]
        public ActionResult Execute(int 登记ID, string 执行时间, int 执行次数, string 执行人工号, string 执行人姓名, string 岗位, string 备注)
        {
            try
            {
                if (登记ID <= 0)
                    return Json(new { success = false, msg = "登记ID无效" });

                if (执行次数 <= 0) 执行次数 = 1;

                // 查询登记信息（只需总次数）
                var totalSql = @"SELECT 总次数 FROM fghis5..医技登记表 WHERE 登记ID = @登记ID";
                var totalCount = db.Database.SqlQuery<int?>(totalSql,
                    new SqlParameter("@登记ID", 登记ID)).FirstOrDefault();

                if (totalCount == null)
                    return Json(new { success = false, msg = "登记记录不存在" });

                var 总次数 = totalCount.Value;

                // 病人退费等场景下已人工结束的登记，不再允许执行
                var 是否结束 = db.Database.SqlQuery<string>(
                    "SELECT ISNULL(是否结束, 'f') FROM fghis5..医技登记表 WHERE 登记ID = @登记ID",
                    new SqlParameter("@登记ID", 登记ID)).FirstOrDefault();

                if (是否结束 == "t")
                    return Json(new { success = false, msg = "该登记已结束，不能再执行" });

                // 获取当前最大执行次数（排除已取消的）
                var maxSql = @"SELECT ISNULL(MAX(本次次数), 0) FROM fghis5..医技执行记录表 WHERE 登记ID = @登记ID AND delete_flag = 'f'";
                var maxCount = db.Database.SqlQuery<int>(maxSql,
                    new SqlParameter("@登记ID", 登记ID)).FirstOrDefault();

                if (maxCount >= 总次数)
                    return Json(new { success = false, msg = "已到达总次数，无需再执行" });

                // 检查本次要执行的次数是否超出剩余次数
                var 剩余次数 = 总次数 - maxCount;
                if (执行次数 > 剩余次数)
                    执行次数 = 剩余次数;

                // 解析执行时间
                DateTime parsedExecTime;
                if (!DateTime.TryParse(执行时间 ?? "", out parsedExecTime))
                    parsedExecTime = DateTime.Now;

                // 批量插入执行记录
                var execSql = @"INSERT INTO fghis5..医技执行记录表 (登记ID, 本次次数, 执行时间, 执行人工号, 执行人姓名, 岗位, 备注)
                                VALUES (@登记ID, @本次次数, @执行时间, @执行人工号, @执行人姓名, @岗位, @备注)";

                for (int i = 1; i <= 执行次数; i++)
                {
                    db.Database.ExecuteSqlCommand(execSql,
                        new SqlParameter("@登记ID", 登记ID),
                        new SqlParameter("@本次次数", maxCount + i),
                        new SqlParameter("@执行时间", parsedExecTime),
                        new SqlParameter("@执行人工号", 执行人工号 ?? ""),
                        new SqlParameter("@执行人姓名", 执行人姓名 ?? ""),
                        new SqlParameter("@岗位", 岗位 ?? ""),
                        new SqlParameter("@备注", 备注 ?? ""));
                }

                var isCompleted = (maxCount + 执行次数) >= 总次数;

                // 提成按实际执行人岗位（谁做归谁）口径核算：执行后同步该单存档提成
                SyncStoredCommission(登记ID);

                return Json(new
                {
                    success = true,
                    msg = "执行成功",
                    本次执行次数 = 执行次数,
                    当前最大次数 = maxCount + 执行次数,
                    总次数 = 总次数,
                    已完成 = isCompleted
                });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 取消执行记录（仅可取消当前最新且未取消的一条）
        /// </summary>
        [HttpPost]
        public ActionResult CancelExecution(int 登记ID, int 本次次数)
        {
            try
            {
                // 验证只能取消最新的一条（与历史弹窗里"仅最新一条可勾选"保持一致）
                var maxSql = @"SELECT ISNULL(MAX(本次次数), 0) FROM fghis5..医技执行记录表
                               WHERE 登记ID = @登记ID AND delete_flag = 'f'";
                var maxCount = db.Database.SqlQuery<int>(maxSql,
                    new SqlParameter("@登记ID", 登记ID)).FirstOrDefault();

                if (maxCount <= 0)
                    return Json(new { success = false, msg = "没有可取消的执行记录" });
                if (本次次数 != maxCount)
                    return Json(new { success = false, msg = "只能取消最新的一条执行记录" });

                var jobNumber = GetCurrentJobNumber();
                var now = DateTime.Now;

                var sql = @"UPDATE fghis5..医技执行记录表
                            SET delete_flag = 't', 执行人工号 = @取消人工号, 执行时间 = @取消时间
                            WHERE 登记ID = @登记ID AND 本次次数 = @本次次数 AND delete_flag = 'f'";

                var affected = db.Database.ExecuteSqlCommand(sql,
                    new SqlParameter("@登记ID", 登记ID),
                    new SqlParameter("@本次次数", 本次次数),
                    new SqlParameter("@取消人工号", jobNumber ?? ""),
                    new SqlParameter("@取消时间", now));

                if (affected <= 0)
                    return Json(new { success = false, msg = "取消失败，记录不存在或已被取消" });

                // 取消后实际执行人/岗位可能变化，同步重算该单存档提成
                SyncStoredCommission(登记ID);
                return Json(new { success = true, msg = "取消成功" });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 结束选中的医技登记，结束后不能再执行
        /// </summary>
        [HttpPost]
        public ActionResult EndRegistration(List<int> 登记IDs)
        {
            try
            {
                if (登记IDs == null || 登记IDs.Count == 0)
                    return Json(new { success = false, msg = "请选择要结束的记录" });

                var sql = @"UPDATE fghis5..医技登记表 SET 是否结束 = 't'
                            WHERE 登记ID = @登记ID AND ISNULL(是否结束, 'f') = 'f'";
                var 已结束条数 = 0;
                foreach (var id in 登记IDs)
                {
                    已结束条数 += db.Database.ExecuteSqlCommand(sql, new SqlParameter("@登记ID", id));
                }

                if (已结束条数 <= 0)
                    return Json(new { success = false, msg = "选中的记录都已是结束状态" });

                return Json(new { success = true, msg = "已结束 " + 已结束条数 + " 条记录，不能再执行" });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 按界面实时口径计算某登记当前应记提成
        /// （分摊不舍位、最终4位；免单专用按总金额；实际执行人岗位优先、无则默认执行人岗位）
        /// </summary>
        private decimal? GetLiveCommission(int 登记ID)
        {
            var sql = @"SELECT ROUND(ISNULL((CASE WHEN b.套餐名称 LIKE N'%免单专用%' THEN fee.总金额 ELSE fee.实付 END
                                                 * b.金额 / NULLIF(fee.总金额, 0)), 0)
                                * ISNULL(c.提成比例, 0) / 100.0, 4)
                        FROM fghis5..医技登记表 r
                        LEFT JOIN fghis5..门诊_收费明细表 b ON CAST(b.结帐ID AS NVARCHAR) + '_' + CAST(b.处方ID AS NVARCHAR) = r.流水号
                            AND b.项目名称 = r.项目名称
                        OUTER APPLY (SELECT ISNULL(
                                                NULLIF(LTRIM(RTRIM(ISNULL((SELECT TOP 1 ee.岗位
                                                                             FROM fghis5..医技执行记录表 ee
                                                                             WHERE ee.登记ID = r.登记ID AND ee.delete_flag = 'f'
                                                                             ORDER BY ee.执行ID DESC),''))), ''),
                                                LTRIM(RTRIM(ISNULL(r.执行人岗位,''))))
                                           AS 岗位) x
                        OUTER APPLY (SELECT TOP 1 提成比例
                                     FROM fghis5..医技项目操作人员提成表 cc
                                     WHERE cc.项目ID = CAST(b.项目ID AS NVARCHAR(50))
                                       AND cc.项目ID IS NOT NULL AND cc.项目ID != ''
                                       AND (ISNULL(LTRIM(RTRIM(cc.套餐名称)),'') = ISNULL(LTRIM(RTRIM(b.套餐名称)),'')
                                            OR ISNULL(LTRIM(RTRIM(cc.套餐名称)),'') = '')
                                       AND (x.岗位 = ''
                                            OR LTRIM(RTRIM(ISNULL(cc.岗位,''))) = x.岗位)
                                     ORDER BY CASE WHEN x.岗位 <> '' AND LTRIM(RTRIM(ISNULL(cc.岗位,''))) = x.岗位 THEN 0 ELSE 1 END,
                                                CASE WHEN ISNULL(LTRIM(RTRIM(cc.套餐名称)),'') = ISNULL(LTRIM(RTRIM(b.套餐名称)),'')
                                                     THEN 0 ELSE 1 END) c
                        OUTER APPLY (SELECT (SELECT ISNULL(SUM(CASE WHEN 支付方式 IN (0,1,31,32,35) THEN 支付金额 ELSE 0 END), 0)
                                             FROM fghis5..门诊_收费支付表 pp WHERE pp.结帐ID = b.结帐ID) AS 实付,
                                            (SELECT ISNULL(总金额, 0) FROM fghis5..门诊_收费发票表 xx WHERE xx.结帐ID = b.结帐ID) AS 总金额
                                     ) fee
                        WHERE r.登记ID = @登记ID";
            return db.Database.SqlQuery<decimal?>(sql,
                new SqlParameter("@登记ID", 登记ID)).FirstOrDefault();
        }

        /// <summary>
        /// 用实时口径刷新某登记的存档提成（用于执行/取消执行后保持一致）
        /// </summary>
        private void SyncStoredCommission(int 登记ID)
        {
            var v = GetLiveCommission(登记ID);
            if (v.HasValue)
                db.Database.ExecuteSqlCommand(
                    "UPDATE fghis5..医技登记表 SET 提成金额 = @提成金额 WHERE 登记ID = @登记ID",
                    new SqlParameter("@提成金额", v.Value),
                    new SqlParameter("@登记ID", 登记ID));
        }

        /// <summary>
        /// 查看执行历史
        /// </summary>
        [HttpGet]
        public ActionResult GetHistory(int 登记ID)
        {
            try
            {
                var regSql = @"SELECT r.登记ID, r.流水号, r.门诊号, r.就诊ID, r.病人姓名, r.项目名称, r.总次数, r.登记时间, r.登记人工号,
                                       r.执行人工号, r.执行人姓名, r.执行人岗位,
                                       ROUND(ISNULL((CASE WHEN b.套餐名称 LIKE N'%免单专用%' THEN fee.总金额 ELSE fee.实付 END
                                                           * b.金额 / NULLIF(fee.总金额, 0)), 0)
                                             * ISNULL(c.提成比例, 0) / 100.0, 4) AS 提成金额
                                FROM fghis5..医技登记表 r
                                LEFT JOIN fghis5..门诊_收费明细表 b ON CAST(b.结帐ID AS NVARCHAR) + '_' + CAST(b.处方ID AS NVARCHAR) = r.流水号
                                    AND b.项目名称 = r.项目名称
                                -- 提成岗位锚点：实际执行人岗位优先（谁做归谁，取最近一次有效执行记录）；
                                -- 没有实际执行记录时用登记默认执行人岗位
                                OUTER APPLY (SELECT ISNULL(
                                                        NULLIF(LTRIM(RTRIM(ISNULL((SELECT TOP 1 ee.岗位
                                                                                     FROM fghis5..医技执行记录表 ee
                                                                                     WHERE ee.登记ID = r.登记ID AND ee.delete_flag = 'f'
                                                                                     ORDER BY ee.执行ID DESC),''))), ''),
                                                        LTRIM(RTRIM(ISNULL(r.执行人岗位,''))))
                                                   AS 岗位) x
                                OUTER APPLY (SELECT TOP 1 提成比例
                                             FROM fghis5..医技项目操作人员提成表 cc
                                             WHERE cc.项目ID = CAST(b.项目ID AS NVARCHAR(50))
                                               AND cc.项目ID IS NOT NULL AND cc.项目ID != ''
                                               AND (ISNULL(LTRIM(RTRIM(cc.套餐名称)),'') = ISNULL(LTRIM(RTRIM(b.套餐名称)),'')
                                                    OR ISNULL(LTRIM(RTRIM(cc.套餐名称)),'') = '')
                                               AND (x.岗位 = ''
                                                    OR LTRIM(RTRIM(ISNULL(cc.岗位,''))) = x.岗位)
                                             ORDER BY CASE WHEN x.岗位 <> ''
                                                            AND LTRIM(RTRIM(ISNULL(cc.岗位,''))) = x.岗位
                                                           THEN 0 ELSE 1 END,
                                                      CASE WHEN ISNULL(LTRIM(RTRIM(cc.套餐名称)),'') = ISNULL(LTRIM(RTRIM(b.套餐名称)),'')
                                                           THEN 0 ELSE 1 END) c
                                OUTER APPLY (
                                    SELECT (SELECT ISNULL(SUM(CASE WHEN 支付方式 IN (0,1,31,32,35) THEN 支付金额 ELSE 0 END), 0)
                                            FROM fghis5..门诊_收费支付表 pp WHERE pp.结帐ID = b.结帐ID) AS 实付,
                                           (SELECT ISNULL(总金额, 0) FROM fghis5..门诊_收费发票表 xx WHERE xx.结帐ID = b.结帐ID) AS 总金额
                                ) fee
                                WHERE r.登记ID = @登记ID";
                var reg = db.Database.SqlQuery<MedicalTechRegistration>(regSql,
                    new SqlParameter("@登记ID", 登记ID)).FirstOrDefault();

                if (reg == null)
                    return Json(new { success = false, msg = "登记记录不存在" }, JsonRequestBehavior.AllowGet);

                var execSql = @"SELECT 执行ID, 登记ID, 本次次数, 执行时间, 执行人工号, 执行人姓名, 岗位, 备注, delete_flag
                                FROM fghis5..医技执行记录表
                                WHERE 登记ID = @登记ID AND delete_flag = 'f'
                                ORDER BY 本次次数 ASC";

                var records = db.Database.SqlQuery<MedicalTechExecution>(execSql,
                    new SqlParameter("@登记ID", 登记ID)).ToList();

                // 格式化执行时间，避免 JSON 返回 /Date(ticks)/
                var formattedRecords = records.Select(r => new
                {
                    r.执行ID,
                    r.登记ID,
                    r.本次次数,
                    执行时间 = r.执行时间?.ToString("yyyy-MM-dd HH:mm"),
                    r.执行人工号,
                    r.执行人姓名,
                    r.岗位,
                    r.备注
                }).ToList();

                return Json(new
                {
                    success = true,
                    病人姓名 = reg.病人姓名,
                    项目名称 = reg.项目名称,
                    总次数 = reg.总次数,
                    已执行次数 = records.Count,
                    执行人工号 = reg.执行人工号,
                    执行人姓名 = reg.执行人姓名,
                    执行人岗位 = reg.执行人岗位,
                    提成金额 = reg.提成金额,
                    records = formattedRecords
                }, JsonRequestBehavior.AllowGet);
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message }, JsonRequestBehavior.AllowGet);
            }
        }

        /// <summary>
        /// 获取当前登录用户信息（供执行弹窗使用）
        /// </summary>
        [HttpGet]
        public ActionResult GetCurrentUser()
        {
            var userId = ((int?)Session["UserId"]) ?? 1;
            var user = db.Users.Find(userId);
            return Json(new
            {
                jobNumber = user?.JobNumber ?? "",
                userName = user?.Name ?? ""
            }, JsonRequestBehavior.AllowGet);
        }

        // ========== 医技执行人员信息维护 ==========

        /// <summary>
        /// 人员信息维护页面
        /// </summary>
        public ActionResult StaffList()
        {
            return View();
        }

        /// <summary>
        /// 查询人员列表
        /// </summary>
        [HttpGet]
        public ActionResult GetStaffList(string name)
        {
            try
            {
                var sql = @"SELECT * FROM fghis5..医技执行人员信息表
                            WHERE @name = '' OR 姓名 LIKE '%' + @name + '%' OR 工号 LIKE '%' + @name + '%'
                            ORDER BY 序号 ASC";

                var result = db.Database.SqlQuery<MedicalTechStaff>(sql,
                    new SqlParameter("@name", (name ?? "").Trim())).ToList();

                return Json(result, JsonRequestBehavior.AllowGet);
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message }, JsonRequestBehavior.AllowGet);
            }
        }

        /// <summary>
        /// 新增/修改人员
        /// </summary>
        [HttpPost]
        public ActionResult SaveStaff(int? 序号, string 工号, string 姓名, string 岗位, string 备注)
        {
            try
            {
                if (string.IsNullOrEmpty(工号))
                    return Json(new { success = false, msg = "工号不能为空" });
                if (string.IsNullOrEmpty(姓名))
                    return Json(new { success = false, msg = "姓名不能为空" });

                if (序号.HasValue)
                {
                    // 修改
                    var sql = @"UPDATE fghis5..医技执行人员信息表
                                SET 工号 = @工号, 姓名 = @姓名, 岗位 = @岗位, 备注 = @备注
                                WHERE 序号 = @序号";
                    db.Database.ExecuteSqlCommand(sql,
                        new SqlParameter("@序号", 序号.Value),
                        new SqlParameter("@工号", 工号 ?? ""),
                        new SqlParameter("@姓名", 姓名 ?? ""),
                        new SqlParameter("@岗位", 岗位 ?? ""),
                        new SqlParameter("@备注", 备注 ?? ""));
                }
                else
                {
                    // 新增
                    var sql = @"INSERT INTO fghis5..医技执行人员信息表 (工号, 姓名, 岗位, 备注)
                                VALUES (@工号, @姓名, @岗位, @备注)";
                    db.Database.ExecuteSqlCommand(sql,
                        new SqlParameter("@工号", 工号 ?? ""),
                        new SqlParameter("@姓名", 姓名 ?? ""),
                        new SqlParameter("@岗位", 岗位 ?? ""),
                        new SqlParameter("@备注", 备注 ?? ""));
                }

                return Json(new { success = true, msg = "保存成功" });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 删除人员
        /// </summary>
        [HttpPost]
        public ActionResult DeleteStaff(int 序号)
        {
            try
            {
                var sql = @"DELETE FROM fghis5..医技执行人员信息表 WHERE 序号 = @序号";
                db.Database.ExecuteSqlCommand(sql, new SqlParameter("@序号", 序号));
                return Json(new { success = true, msg = "删除成功" });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        // ========== 医技项目默认次数 ==========

        /// <summary>
        /// 项目默认次数页面
        /// </summary>
        public ActionResult DefaultCount()
        {
            return View();
        }

        /// <summary>
        /// 查询项目默认次数列表（按项目ID匹配；name 仅用于维护页按名称搜索）
        /// </summary>
        [HttpGet]
        public ActionResult GetDefaultCountList(string name, string 项目ID)
        {
            try
            {
                var sql = @"SELECT * FROM fghis5..医技项目默认次数表
                            WHERE (@name = '' OR 项目名称 = @name)
                              AND (@项目ID = '' OR 项目ID = @项目ID)
                            ORDER BY 序号 ASC";

                var result = db.Database.SqlQuery<MedicalTechDefaultCount>(sql,
                    new SqlParameter("@name", (name ?? "").Trim()),
                    new SqlParameter("@项目ID", (项目ID ?? "").Trim())).ToList();

                return Json(result, JsonRequestBehavior.AllowGet);
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message }, JsonRequestBehavior.AllowGet);
            }
        }

        /// <summary>
        /// 新增/修改项目默认次数
        /// </summary>
        [HttpPost]
        public ActionResult SaveDefaultCount(int? 序号, string 项目名称, int 默认总次数, string 项目ID)
        {
            try
            {
                if (string.IsNullOrEmpty(项目名称))
                    return Json(new { success = false, msg = "项目名称不能为空" });
                if (默认总次数 <= 0)
                    return Json(new { success = false, msg = "默认总次数必须大于0" });

                项目ID = (项目ID ?? "").Trim();
                object 项目IDValue = string.IsNullOrEmpty(项目ID) ? (object)DBNull.Value : 项目ID;

                if (序号.HasValue)
                {
                    var sql = @"UPDATE fghis5..医技项目默认次数表
                                SET 项目ID = @项目ID, 项目名称 = @项目名称, 默认总次数 = @默认总次数
                                WHERE 序号 = @序号";
                    db.Database.ExecuteSqlCommand(sql,
                        new SqlParameter("@序号", 序号.Value),
                        new SqlParameter("@项目ID", 项目IDValue),
                        new SqlParameter("@项目名称", 项目名称 ?? ""),
                        new SqlParameter("@默认总次数", 默认总次数));
                }
                else
                {
                    var sql = @"INSERT INTO fghis5..医技项目默认次数表 (项目ID, 项目名称, 默认总次数)
                                VALUES (@项目ID, @项目名称, @默认总次数)";
                    db.Database.ExecuteSqlCommand(sql,
                        new SqlParameter("@项目ID", 项目IDValue),
                        new SqlParameter("@项目名称", 项目名称 ?? ""),
                        new SqlParameter("@默认总次数", 默认总次数));
                }

                return Json(new { success = true, msg = "保存成功" });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 删除项目默认次数
        /// </summary>
        [HttpPost]
        public ActionResult DeleteDefaultCount(int 序号)
        {
            try
            {
                var sql = @"DELETE FROM fghis5..医技项目默认次数表 WHERE 序号 = @序号";
                db.Database.ExecuteSqlCommand(sql, new SqlParameter("@序号", 序号));
                return Json(new { success = true, msg = "删除成功" });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        // ========== 医技项目操作人员提成维护 ==========

        /// <summary>
        /// 医技项目操作人员提成维护页面
        /// </summary>
        public ActionResult Commission()
        {
            return View();
        }

        /// <summary>
        /// 查询提成配置列表
        /// </summary>
        [HttpGet]
        public ActionResult GetCommissionList(string name)
        {
            try
            {
                var sql = @"SELECT * FROM fghis5..医技项目操作人员提成表
                            WHERE @name = '' OR 项目名称 LIKE '%' + @name + '%'
                            ORDER BY 序号 ASC";

                var result = db.Database.SqlQuery<MedicalTechCommission>(sql,
                    new SqlParameter("@name", (name ?? "").Trim())).ToList();

                return Json(result, JsonRequestBehavior.AllowGet);
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message }, JsonRequestBehavior.AllowGet);
            }
        }

        /// <summary>
        /// 新增/修改提成配置
        /// </summary>
        [HttpPost]
        public ActionResult SaveCommission(int? 序号, string 套餐名称, string 项目ID, string 项目名称, string 岗位, decimal 提成比例)
        {
            try
            {
                if (string.IsNullOrEmpty(项目名称))
                    return Json(new { success = false, msg = "项目名称不能为空" });
                if (string.IsNullOrEmpty(岗位))
                    return Json(new { success = false, msg = "岗位不能为空" });
                if (提成比例 <= 0)
                    return Json(new { success = false, msg = "提成比例必须大于0" });

                套餐名称 = (套餐名称 ?? "").Trim();
                object 套餐名称Value = string.IsNullOrEmpty(套餐名称) ? (object)DBNull.Value : 套餐名称;
                项目ID = (项目ID ?? "").Trim();
                object 项目IDValue = string.IsNullOrEmpty(项目ID) ? (object)DBNull.Value : 项目ID;

                // 查重：套餐名(空=通用) + 项目ID/名称 + 岗位（排除自身）
                var checkSql = @"SELECT COUNT(*) FROM fghis5..医技项目操作人员提成表
                                WHERE 岗位 = @岗位
                                  AND ISNULL(LTRIM(RTRIM(套餐名称)),'') = @套餐名
                                  AND ((@项目ID != '' AND 项目ID = @项目ID)
                                       OR (@项目ID = '' AND 项目名称 = @项目名称))
                                  AND (@序号 IS NULL OR 序号 != @序号)";
                var exists = db.Database.SqlQuery<int>(checkSql,
                    new SqlParameter("@套餐名", 套餐名称 ?? ""),
                    new SqlParameter("@项目ID", 项目ID ?? ""),
                    new SqlParameter("@项目名称", 项目名称 ?? ""),
                    new SqlParameter("@岗位", 岗位 ?? ""),
                    new SqlParameter("@序号", (object)序号 ?? DBNull.Value)
                ).FirstOrDefault() > 0;

                if (exists)
                    return Json(new { success = false, msg = "该套餐该项目在该岗位下已配置提成比例，请勿重复" });

                if (序号.HasValue)
                {
                    var sql = @"UPDATE fghis5..医技项目操作人员提成表
                                SET 套餐名称 = @套餐名称, 项目ID = @项目ID, 项目名称 = @项目名称,
                                    岗位 = @岗位, 提成比例 = @提成比例
                                WHERE 序号 = @序号";
                    db.Database.ExecuteSqlCommand(sql,
                        new SqlParameter("@序号", 序号.Value),
                        new SqlParameter("@套餐名称", 套餐名称Value),
                        new SqlParameter("@项目ID", 项目IDValue),
                        new SqlParameter("@项目名称", 项目名称 ?? ""),
                        new SqlParameter("@岗位", 岗位 ?? ""),
                        new SqlParameter("@提成比例", 提成比例));
                }
                else
                {
                    var sql = @"INSERT INTO fghis5..医技项目操作人员提成表 (套餐名称, 项目ID, 项目名称, 岗位, 提成比例)
                                VALUES (@套餐名称, @项目ID, @项目名称, @岗位, @提成比例)";
                    db.Database.ExecuteSqlCommand(sql,
                        new SqlParameter("@套餐名称", 套餐名称Value),
                        new SqlParameter("@项目ID", 项目IDValue),
                        new SqlParameter("@项目名称", 项目名称 ?? ""),
                        new SqlParameter("@岗位", 岗位 ?? ""),
                        new SqlParameter("@提成比例", 提成比例));
                }

                return Json(new { success = true, msg = "保存成功" });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 删除提成配置
        /// </summary>
        [HttpPost]
        public ActionResult DeleteCommission(int 序号)
        {
            try
            {
                var sql = @"DELETE FROM fghis5..医技项目操作人员提成表 WHERE 序号 = @序号";
                db.Database.ExecuteSqlCommand(sql, new SqlParameter("@序号", 序号));
                return Json(new { success = true, msg = "删除成功" });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 执行记录查询页面
        /// </summary>
        public ActionResult ExecutionRecords()
        {
            return View();
        }

        /// <summary>
        /// 查询执行记录
        /// </summary>
        [HttpGet]
        public ActionResult GetExecutionRecords(string bdate, string edate, string name)
        {
            if (string.IsNullOrEmpty(bdate))
                bdate = DateTime.Today.ToString("yyyy-MM-dd");
            if (string.IsNullOrEmpty(edate))
                edate = DateTime.Today.ToString("yyyy-MM-dd");

            try
            {
                var 本次执行平衡 = MoneyAllocationSql.Balanced("本次执行金额原始", "g.登记ID", "g.执行时间 DESC", 2);

                var sql = $@"WITH 支付汇总 AS (
                    SELECT 结帐ID, CAST(SUM(支付金额) AS DECIMAL(28,10)) AS 实收金额
                    FROM fghis5..门诊_收费支付表
                    WHERE 支付方式 != '6'
                    GROUP BY 结帐ID
                )
                -- 本次执行金额：每次执行按 实收 × 项目金额 /（整单总金额 × 登记总次数）分摊。
                -- 分摊值带小数，逐行取整后相加会和合计差几分钱，所以按登记ID平衡到分（最大余数法）
                SELECT g.*, {本次执行平衡} AS 本次执行金额
                FROM (
                SELECT r.登记ID,
                       CONVERT(varchar, MAX(e.执行时间), 20) AS 执行时间,
                       r.病人姓名, r.项目名称,
                       MAX(b.套餐名称) AS 套餐名称,
                       COUNT(*) AS 本次执行次数,
                       SUM(ISNULL(CAST(p.实收金额 AS DECIMAL(28,10)) * CAST(b.金额 AS DECIMAL(28,10)) / NULLIF(CAST(a.总金额 AS DECIMAL(28,10)) * r.总次数, 0), 0)) AS 本次执行金额原始,
                       MAX(r.提成金额) AS 操作人提成,
                       MAX(b.数量) AS 数量,
                       ISNULL(MAX(dc.默认总次数), 1) AS 默认次数,
                       r.总次数,
                       MAX(e.本次次数) AS 最新本次次数,
                       MAX(e.执行人姓名) AS 执行人姓名,
                       MAX(e.岗位) AS 岗位,
                       MAX(e.备注) AS 备注
                FROM fghis5..医技执行记录表 e
                JOIN fghis5..医技登记表 r ON e.登记ID = r.登记ID
                LEFT JOIN fghis5..门诊_收费明细表 b ON CAST(b.结帐ID AS NVARCHAR) + '_' + CAST(b.处方ID AS NVARCHAR) = r.流水号
                    AND b.项目名称 = r.项目名称
                LEFT JOIN fghis5..门诊_收费发票表 a ON a.结帐ID = b.结帐ID
                LEFT JOIN 支付汇总 p ON p.结帐ID = a.结帐ID
                LEFT JOIN fghis5..医技项目默认次数表 dc ON dc.项目ID = CAST(b.项目ID AS NVARCHAR)
                WHERE e.delete_flag = 'f'
                  AND CONVERT(date, e.执行时间) BETWEEN @bdate AND @edate
                  AND (@name = '' OR r.病人姓名 LIKE '%' + @name + '%' OR r.项目名称 LIKE '%' + @name + '%')
                GROUP BY r.登记ID,e.执行时间, r.病人姓名, r.项目名称, r.总次数
                ) g
                ORDER BY g.执行时间 DESC";

                var result = db.Database.SqlQuery<ExecutionRecordQuery>(sql,
                    new SqlParameter("@bdate", QueryHelper.ParseDate(bdate)),
                    new SqlParameter("@edate", QueryHelper.ParseDate(edate)),
                    new SqlParameter("@name", (name ?? "").Trim())).ToList();

                return Json(result, JsonRequestBehavior.AllowGet);
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message }, JsonRequestBehavior.AllowGet);
            }
        }

        /// <summary>
        /// 修改总次数
        /// </summary>
        [HttpPost]
        public ActionResult UpdateTotalCount(List<int> 登记IDs, int 新总次数)
        {
            try
            {
                if (登记IDs == null || 登记IDs.Count == 0)
                    return Json(new { success = false, msg = "请选择要修改的记录" });
                if (新总次数 <= 0)
                    return Json(new { success = false, msg = "总次数必须大于0" });

                var sql = @"UPDATE fghis5..医技登记表 SET 总次数 = @总次数 WHERE 登记ID = @登记ID";
                foreach (var id in 登记IDs)
                {
                    db.Database.ExecuteSqlCommand(sql,
                        new SqlParameter("@总次数", 新总次数),
                        new SqlParameter("@登记ID", id));
                }

                return Json(new { success = true, msg = "修改成功，共修改 " + 登记IDs.Count + " 条记录" });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 修改备注
        /// </summary>
        [HttpPost]
        public ActionResult UpdateRemark(List<int> 登记IDs, string 新备注)
        {
            try
            {
                if (登记IDs == null || 登记IDs.Count == 0)
                    return Json(new { success = false, msg = "请选择要修改的记录" });

                var sql = @"UPDATE fghis5..医技执行记录表 SET 备注 = @备注 WHERE 登记ID = @登记ID AND delete_flag = 'f'";
                foreach (var id in 登记IDs)
                {
                    db.Database.ExecuteSqlCommand(sql,
                        new SqlParameter("@备注", 新备注 ?? ""),
                        new SqlParameter("@登记ID", id));
                }

                return Json(new { success = true, msg = "修改成功，共修改 " + 登记IDs.Count + " 条记录" });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        // GET: /MedicalTech/MaterialInbound
        public ActionResult MaterialInbound()
        {
            return View();
        }

        /// <summary>
        /// 耗材入库查询（跨Oracle库：金蝶EAS）
        /// GET /MedicalTech/GetMaterialInbound?bdate=2026-08-01&edate=2026-08-31&kw=物料编码/名称/拼音首字母
        /// </summary>
        [HttpGet]
        public ActionResult GetMaterialInbound(string bdate, string edate, string kw)
        {
            try
            {
                if (string.IsNullOrEmpty(bdate)) bdate = DateTime.Today.ToString("yyyy-MM-dd");
                if (string.IsNullOrEmpty(edate)) edate = DateTime.Today.ToString("yyyy-MM-dd");
                var b = DateTime.Parse(bdate);
                var e = DateTime.Parse(edate);

                var sql = @"SELECT a.faudittime, a.fnumber, g.fname_l2, c.fnumber, c.fname_l2, c.FModel,
                                   d.fnumber, d.FNAME_L2, b2.flot, b2.fexp, f.fname_l2, b2.FQty, p.fname_l2,
                                   lGroup.fname_l2
                            FROM kingdee.t_im_materialreqbill a
                                 INNER JOIN kingdee.t_im_materialreqbillentry b2 ON a.fid = b2.fparentid
                                 INNER JOIN kingdee.t_bd_material c ON c.fid = b2.fmaterialid
                                 INNER JOIN kingdee.T_BD_AsstAttrValue d ON d.fid = b2.fassistpropertyid
                                 INNER JOIN kingdee.T_BD_MeasureUnit f ON b2.funitid = f.fid
                                 INNER JOIN kingdee.T_DB_WAREHOUSE g ON g.fid = b2.fwarehouseid
                                 INNER JOIN kingdee.t_pm_user p ON a.fcreatorid = p.fid
                                 LEFT  JOIN kingdee.T_BD_MaterialGroup lGroup ON lGroup.fid = c.FMATERIALGROUPID
                            WHERE a.fstorageorgunitid = 'MsoAAAGNfOPM567U'
                              AND a.fcostcenterorgunitid = 'MsoAAASRHsPM567U'
                              AND a.faudittime >= :bdate
                              AND a.faudittime < :edate + 1
                              -- AND lGroup.fname_l2 = '医用耗材'   -- 已注释：显示所有类别耗材
                            ORDER BY a.faudittime";
                var cs = ConfigurationManager.ConnectionStrings["EAS_Oracle"].ConnectionString;
                var list = new List<MaterialInboundItem>();
                using (var conn = new OracleConnection(cs))
                {
                    conn.Open();
                    using (var cmd = new OracleCommand(sql, conn))
                    {
                        cmd.Parameters.Add("bdate", OracleDbType.Date).Value = b;
                        cmd.Parameters.Add("edate", OracleDbType.Date).Value = e;
                        using (var rd = cmd.ExecuteReader())
                        {
                            while (rd.Read())
                            {
                                list.Add(new MaterialInboundItem
                                {
                                    ckrq = rd.IsDBNull(0) ? null : rd.GetDateTime(0).ToString("yyyy-MM-dd HH:mm"),
                                    ckdh = rd.IsDBNull(1) ? null : rd.GetString(1),
                                    ckmc = rd.IsDBNull(2) ? null : rd.GetString(2),
                                    wlbm = rd.IsDBNull(3) ? null : rd.GetString(3),
                                    wlmc = rd.IsDBNull(4) ? null : rd.GetString(4),
                                    gg = rd.IsDBNull(5) ? null : rd.GetString(5),
                                    cdbm = rd.IsDBNull(6) ? null : rd.GetString(6),
                                    cdmc = rd.IsDBNull(7) ? null : rd.GetString(7),
                                    ph = rd.IsDBNull(8) ? null : rd.GetString(8),
                                    xq = rd.IsDBNull(9) ? null : rd.GetDateTime(9).ToString("yyyy-MM-dd"),
                                    dw = rd.IsDBNull(10) ? null : rd.GetString(10),
                                    sl = rd.IsDBNull(11) ? (decimal?)null : rd.GetDecimal(11),
                                    ckr = rd.IsDBNull(12) ? null : rd.GetString(12),
                                    wllb = rd.IsDBNull(13) ? null : rd.GetString(13),
                                });
                            }
                        }
                    }
                }

                // 关键字过滤：物料编码 / 物料名称 / 物料名称拼音首字母
                if (!string.IsNullOrWhiteSpace(kw))
                {
                    var k = kw.Trim();
                    var upper = k.ToUpperInvariant();
                    list = list.Where(x =>
                        (x.wlbm != null && x.wlbm.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (x.wlmc != null && x.wlmc.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        GetPinyinInitials(x.wlmc).IndexOf(upper, StringComparison.Ordinal) >= 0
                    ).ToList();
                }
                // 本地已审核集合（单号|物料编码|批号），用于页面标记「已审核」
                var auditedKeys = new HashSet<string>();
                try
                {
                    auditedKeys = new HashSet<string>(db.Database.SqlQuery<string>(
                        "SELECT 唯一键 FROM fghis5..耗材入库表 WHERE 唯一键 IS NOT NULL").ToList());
                }
                catch { /* 本地表尚未创建时忽略 */ }

                foreach (var it in list)
                {
                    it.已审核 = auditedKeys.Contains((it.ckdh ?? "") + "|" + (it.wlbm ?? "") + "|" + (it.ph ?? ""));
                }

                // 按入库日期倒序
                list = list.OrderByDescending(x => x.ckrq).ToList();

                return Json(list, JsonRequestBehavior.AllowGet);
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message }, JsonRequestBehavior.AllowGet);
            }
        }

        /// <summary>
        /// 取中文串的拼音首字母（大写）。如“一次性使用” -> “YXC”；
        /// 英文/数字原样保留大写，其余非汉字字符忽略。
        /// </summary>
        private static string GetPinyinInitials(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder();
            var gb = Encoding.GetEncoding("gb2312");
            foreach (char c in text)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))
                {
                    sb.Append(char.ToUpperInvariant(c));
                    continue;
                }
                if (c < 128) continue; // 数字/标点等忽略
                var bytes = gb.GetBytes(c.ToString());
                if (bytes.Length != 2) continue; // 非GB2312汉字，忽略
                var code = (bytes[0] << 8) | bytes[1];
                var initial = GetPinyinInitial(code);
                if (initial != '\0') sb.Append(initial);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 按 GB2312 区位码边界表取汉字拼音首字母（A~Z，不含 I/U/V）
        /// </summary>
        private static char GetPinyinInitial(int code)
        {
            var bounds = new[]
            {
                0xB0A1, 0xB0C5, 0xB2C1, 0xB4EE, 0xB6EA, 0xB7A2, 0xB8C1, 0xB9FE,
                0xBBF7, 0xBFA6, 0xC0AC, 0xC2E8, 0xC4C3, 0xC5B6, 0xC5BE, 0xC6DA,
                0xC8BB, 0xC8F6, 0xCBFA, 0xCDDA, 0xCEF4, 0xD1B9, 0xD4D1
            };
            const string initials = "ABCDEFGHJKLMNOPQRSTWXYZ";
            if (code < bounds[0]) return '\0';
            for (int i = 0; i < bounds.Length - 1; i++)
            {
                if (code >= bounds[i] && code < bounds[i + 1]) return initials[i];
            }
            return 'Z';
        }

        private string GetCurrentJobNumber()
        {
            var userId = ((int?)Session["UserId"]) ?? 1;
            var user = db.Users.Find(userId);
            return user?.JobNumber ?? "";
        }

        private string GetCurrentUserName()
        {
            var userId = ((int?)Session["UserId"]) ?? 1;
            var user = db.Users.Find(userId);
            return user?.Name ?? "";
        }

        // ========== 耗材管理：审核落库 & 出库 ==========

        // GET: /MedicalTech/MaterialOutbound
        public ActionResult MaterialOutbound()
        {
            return View();
        }

        /// <summary>
        /// 出库「关联耗材名称」下拉数据：本地已审核且剩余数量>0 的入库记录
        /// GET /MedicalTech/GetLocalMaterialInbound?kw=编码/名称/拼音首字母/批号
        /// </summary>
        [HttpGet]
        public ActionResult GetLocalMaterialInbound(string kw)
        {
            try
            {
                var sql = @"SELECT 序号,
                                   CONVERT(varchar(19), 入库日期, 120) AS 入库日期,
                                   单号, 仓库, 物料编码, 物料名称, 规格, 产地编码, 产地名称, 批号,
                                   CONVERT(varchar(10), 有效期, 120) AS 有效期,
                                   单位, 数量, 入库人, 物料类别, 状态, 剩余数量
                            FROM fghis5..耗材入库表
                            WHERE 状态 = '已审核' AND ISNULL(剩余数量, 数量) > 0
                            ORDER BY 序号 DESC";
                var list = db.Database.SqlQuery<LocalMaterialInbound>(sql).ToList();

                if (!string.IsNullOrWhiteSpace(kw))
                {
                    var k = kw.Trim();
                    var upper = k.ToUpperInvariant();
                    list = list.Where(x =>
                        (x.物料编码 != null && x.物料编码.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (x.物料名称 != null && x.物料名称.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (x.批号 != null && x.批号.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        GetPinyinInitials(x.物料名称).IndexOf(upper, StringComparison.Ordinal) >= 0
                    ).ToList();
                }

                return Json(list, JsonRequestBehavior.AllowGet);
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message }, JsonRequestBehavior.AllowGet);
            }
        }

        /// <summary>
        /// 审核耗材入库：把勾选的 EAS 记录写入本地耗材入库表（按 单号+物料编码+批号 去重）
        /// POST /MedicalTech/AuditMaterialInbound  body: { items:[...], 审核人:"张三" }
        /// </summary>
        [HttpPost]
        public ActionResult AuditMaterialInbound(List<MaterialInboundItem> items, string 审核人)
        {
            try
            {
                if (items == null || items.Count == 0)
                    return Json(new { success = false, msg = "请先勾选要审核的记录" });
                if (string.IsNullOrWhiteSpace(审核人))
                    return Json(new { success = false, msg = "请选择审核人" });

                int ok = 0, dup = 0, 冲减 = 0;
                var now = DateTime.Now;
                using (var tx = db.Database.BeginTransaction())
                {
                    foreach (var it in items)
                    {
                        var key = (it.ckdh ?? "") + "|" + (it.wlbm ?? "") + "|" + (it.ph ?? "");
                        var exists = db.Database.SqlQuery<int>(
                            "SELECT COUNT(*) FROM fghis5..耗材入库表 WHERE 唯一键 = @key",
                            new SqlParameter("@key", key)).FirstOrDefault();
                        if (exists > 0) { dup++; continue; }

                        // 负数入库（退耗/作废）不增加库存：冲减同物料原入库行的剩余数量。
                        // 负数行本身以「作废」状态落库，唯一键去重保证重复审核不会重复冲减。
                        if (it.sl.HasValue && it.sl.Value < 0)
                        {
                            冲减负数入库(it, 审核人, now, key);
                            冲减++;
                            continue;
                        }

                        写入入库行(it, 审核人, now, key, "已审核", it.sl);
                        ok++;
                    }
                    tx.Commit();
                }

                return Json(new
                {
                    success = true,
                    msg = "审核成功 " + ok + " 条" + (冲减 > 0 ? "，作废冲减 " + 冲减 + " 条" : "") + (dup > 0 ? "，" + dup + " 条已审核过跳过" : "")
                });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        // 负数入库冲减：按 物料编码+批号 找已审核正数行扣减剩余数量；批号对不上时放宽到同物料编码，
        // 多批次按入库日期倒序（最近一批先冲）。可冲减量不足直接报错，整单回滚，绝不写出负库存。
        private void 冲减负数入库(MaterialInboundItem it, string 审核人, DateTime now, string key)
        {
            var need = -it.sl.Value;

            var 候选 = 查可冲减行(it, 限定同批号: true);
            if (候选.Sum(x => x.剩余数量 ?? 0) < need)
                候选 = 查可冲减行(it, 限定同批号: false);

            var 可用 = 候选.Sum(x => x.剩余数量 ?? 0);
            if (可用 < need)
                throw new Exception("负数入库冲减失败：" + (it.wlmc ?? it.wlbm ?? "") +
                    "，需冲减 " + need + "，当前可冲减库存 " + 可用);

            写入入库行(it, 审核人, now, key, "作废", 0);

            var 余 = need;
            foreach (var row in 候选)
            {
                if (余 <= 0) break;
                var 扣 = Math.Min(余, row.剩余数量 ?? 0);
                if (扣 <= 0) continue;
                db.Database.ExecuteSqlCommand(
                    "UPDATE fghis5..耗材入库表 SET 剩余数量 = ISNULL(剩余数量, 数量) - @q WHERE 序号 = @id",
                    new SqlParameter("@q", 扣),
                    new SqlParameter("@id", row.序号));
                余 -= 扣;
            }
        }

        private class 可冲减入库行
        {
            public int 序号 { get; set; }
            public decimal? 剩余数量 { get; set; }
        }

        private List<可冲减入库行> 查可冲减行(MaterialInboundItem it, bool 限定同批号)
        {
            var sql = @"SELECT 序号, ISNULL(剩余数量, 数量) AS 剩余数量
                        FROM fghis5..耗材入库表
                        WHERE 状态 = '已审核'
                          AND ISNULL(剩余数量, 数量) > 0
                          AND (物料编码 = @bm OR (物料编码 IS NULL AND @bm IS NULL))";
            var ps = new List<SqlParameter> { new SqlParameter("@bm", (object)it.wlbm ?? DBNull.Value) };
            if (限定同批号)
            {
                sql += @" AND ((@ph IS NOT NULL AND 批号 = @ph) OR (@ph IS NULL AND 批号 IS NULL))";
                ps.Add(new SqlParameter("@ph", (object)it.ph ?? DBNull.Value));
            }
            sql += " ORDER BY 入库日期 DESC, 序号 DESC";
            return db.Database.SqlQuery<可冲减入库行>(sql, ps.ToArray()).ToList();
        }

        private void 写入入库行(MaterialInboundItem it, string 审核人, DateTime now, string key, string 状态, decimal? 剩余数量)
        {
            db.Database.ExecuteSqlCommand(
                @"INSERT INTO fghis5..耗材入库表
                  (入库日期, 单号, 仓库, 物料编码, 物料名称, 规格, 产地编码, 产地名称, 批号, 有效期,
                   单位, 数量, 入库人, 物料类别, 审核时间, 审核人, 状态, 剩余数量, 唯一键)
                  VALUES (@入库日期, @单号, @仓库, @物料编码, @物料名称, @规格, @产地编码, @产地名称, @批号, @有效期,
                    @单位, @数量, @入库人, @物料类别, @审核时间, @审核人, @状态, @剩余数量, @唯一键)",
                new SqlParameter("@入库日期", (object)ParseDate(it.ckrq) ?? DBNull.Value),
                new SqlParameter("@单号", (object)it.ckdh ?? DBNull.Value),
                new SqlParameter("@仓库", (object)it.ckmc ?? DBNull.Value),
                new SqlParameter("@物料编码", (object)it.wlbm ?? DBNull.Value),
                new SqlParameter("@物料名称", (object)it.wlmc ?? DBNull.Value),
                new SqlParameter("@规格", (object)it.gg ?? DBNull.Value),
                new SqlParameter("@产地编码", (object)it.cdbm ?? DBNull.Value),
                new SqlParameter("@产地名称", (object)it.cdmc ?? DBNull.Value),
                new SqlParameter("@批号", (object)it.ph ?? DBNull.Value),
                new SqlParameter("@有效期", (object)ParseDate(it.xq) ?? DBNull.Value),
                new SqlParameter("@单位", (object)it.dw ?? DBNull.Value),
                new SqlParameter("@数量", (object)it.sl ?? DBNull.Value),
                new SqlParameter("@入库人", (object)it.ckr ?? DBNull.Value),
                new SqlParameter("@物料类别", (object)it.wllb ?? DBNull.Value),
                new SqlParameter("@审核时间", now),
                new SqlParameter("@审核人", 审核人 ?? ""),
                new SqlParameter("@状态", 状态),
                new SqlParameter("@剩余数量", (object)剩余数量 ?? DBNull.Value),
                new SqlParameter("@唯一键", key));
        }

        private static DateTime? ParseDate(string s)
        {
            DateTime d;
            if (DateTime.TryParse(s, out d)) return d;
            return null;
        }

        // 出库单号 = CK + 秒 + 2位序号，跟套餐自动扣减的「TC/TCR + 秒 + 序号」同一套命名。
        // 序号在锁内按秒重置：原来只用秒级时间戳，同一秒保存两次会撞主键（双击「保存出库」就能触发）
        private static readonly object 单号锁 = new object();
        private static string 单号秒位 = "";
        private static int 单号序号 = 0;

        private static string 新出库单号()
        {
            lock (单号锁)
            {
                var 秒 = DateTime.Now.ToString("yyyyMMddHHmmss");
                if (秒 != 单号秒位) { 单号秒位 = 秒; 单号序号 = 0; }
                单号序号++;
                return "CK" + 秒 + 单号序号.ToString("D2");
            }
        }

        /// <summary>
        /// 保存耗材出库（一单多条），校验并扣减剩余数量
        /// POST /MedicalTech/SaveMaterialOutbound
        /// </summary>
        [HttpPost]
        public ActionResult SaveMaterialOutbound(string 出库日期, string 领用人, string 发料人签字, string 登记人, string 备注, List<MaterialOutboundLine> lines)
        {
            try
            {
                if (lines == null || lines.Count == 0)
                    return Json(new { success = false, msg = "请至少添加一条出库明细" });
                if (string.IsNullOrWhiteSpace(领用人))
                    return Json(new { success = false, msg = "请选择领用人" });
                if (string.IsNullOrWhiteSpace(发料人签字))
                    return Json(new { success = false, msg = "请填写发料人签字" });

                var 单号 = 新出库单号();
                // 兜底：进程刚重启时进程内序号被清零，同一秒里可能已有旧号，往后顺延到没被占用的
                while (db.Database.SqlQuery<int>(
                    "SELECT COUNT(*) FROM fghis5..耗材出库单 WHERE 出库单号 = @no",
                    new SqlParameter("@no", 单号)).FirstOrDefault() > 0)
                {
                    单号 = 新出库单号();
                }
                var 出库D = ParseDate(出库日期) ?? DateTime.Now;

                using (var tx = db.Database.BeginTransaction())
                {
                    // 来源标识 是幂等键（列 NOT NULL + 唯一索引）：手工出库用单号，
                    // 与套餐自动扣减的「结帐ID_处方ID_套餐名称」、退费回冲的「回冲_...」区分。
                    db.Database.ExecuteSqlCommand(
                        @"INSERT INTO fghis5..耗材出库单 (出库单号, 出库日期, 领用人, 发料人签字, 登记人, 登记时间, 备注, 来源标识)
                          VALUES (@出库单号, @出库日期, @领用人, @发料人签字, @登记人, GETDATE(), @备注, @来源标识)",
                        new SqlParameter("@出库单号", 单号),
                        new SqlParameter("@出库日期", 出库D),
                        new SqlParameter("@领用人", 领用人 ?? ""),
                        new SqlParameter("@发料人签字", 发料人签字 ?? ""),
                        new SqlParameter("@登记人", 登记人 ?? ""),
                        new SqlParameter("@备注", (object)备注 ?? DBNull.Value),
                        new SqlParameter("@来源标识", 单号));

                    foreach (var line in lines)
                    {
                        if (line.关联入库序号 == null)
                            throw new Exception("出库明细缺少关联入库记录");
                        if (line.领用数量 == null || line.领用数量 <= 0)
                            throw new Exception("领用数量必须大于 0");

                        var remain = db.Database.SqlQuery<decimal?>(
                            "SELECT 剩余数量 FROM fghis5..耗材入库表 WHERE 序号 = @id",
                            new SqlParameter("@id", line.关联入库序号.Value)).FirstOrDefault();

                        if (remain == null)
                            throw new Exception("关联入库记录不存在（序号 " + line.关联入库序号 + "）");
                        if (line.领用数量 > remain)
                            throw new Exception("领用数量超过剩余数量：" + (line.耗材名称 ?? "") + "（剩余 " + remain + "）");

                        db.Database.ExecuteSqlCommand(
                            @"INSERT INTO fghis5..耗材出库明细
                              (出库单号, 关联入库序号, 物料编码, 耗材名称, 规格型号, 单位, 批号, 领用数量, 到库日期, 保质期)
                              VALUES (@出库单号, @关联入库序号, @物料编码, @耗材名称, @规格型号, @单位, @批号, @领用数量, @到库日期, @保质期)",
                            new SqlParameter("@出库单号", 单号),
                            new SqlParameter("@关联入库序号", line.关联入库序号.Value),
                            new SqlParameter("@物料编码", (object)line.物料编码 ?? DBNull.Value),
                            new SqlParameter("@耗材名称", (object)line.耗材名称 ?? DBNull.Value),
                            new SqlParameter("@规格型号", (object)line.规格型号 ?? DBNull.Value),
                            new SqlParameter("@单位", (object)line.单位 ?? DBNull.Value),
                            new SqlParameter("@批号", (object)line.批号 ?? DBNull.Value),
                            new SqlParameter("@领用数量", line.领用数量.Value),
                            new SqlParameter("@到库日期", (object)ParseDate(line.到库日期) ?? DBNull.Value),
                            new SqlParameter("@保质期", (object)ParseDate(line.保质期) ?? DBNull.Value));

                        db.Database.ExecuteSqlCommand(
                            @"UPDATE fghis5..耗材入库表 SET 剩余数量 = 剩余数量 - @qty WHERE 序号 = @id",
                            new SqlParameter("@qty", line.领用数量.Value),
                            new SqlParameter("@id", line.关联入库序号.Value));
                    }

                    tx.Commit();
                }

                return Json(new { success = true, msg = "出库成功，单号：" + 单号 });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 撤销用的 IN 参数：每次都要新建实例，SqlParameter 一旦被某个命令收进
        /// SqlParameterCollection 就不能再给别的命令用（否则报「已包含 SqlParameter」）
        /// </summary>
        private static SqlParameter[] 建单号参数(List<string> 单号s)
        {
            return 单号s.Select((s, i) => new SqlParameter("@p" + i, s)).ToArray();
        }

        /// <summary>
        /// 撤销手工出库单（整单撤销）：领用数量加回耗材入库表.剩余数量，删除出库单与明细，
        /// 并把明细返回给页面，由页面回填到「出库登记」等待重新保存
        /// POST /MedicalTech/RevokeMaterialOutbound  body: { 出库单号: ["CK...", ...] }
        /// </summary>
        [HttpPost]
        public ActionResult RevokeMaterialOutbound(string[] 出库单号)
        {
            try
            {
                var 单号s = (出库单号 ?? new string[0])
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => x.Trim())
                    .Distinct()
                    .ToList();
                if (单号s.Count == 0)
                    return Json(new { success = false, msg = "请先勾选要撤销的出库记录" });

                var inClause = string.Join(", ", 单号s.Select((s, i) => "@p" + i));

                using (var tx = db.Database.BeginTransaction())
                {
                    // 套餐自动扣减/退费回冲的单子不能撤销：它们的 来源标识 是幂等键，
                    // 删掉之后每日 02:00 的自动任务会把同一笔再扣一遍，库存会重复扣
                    var 来源s = db.Database.SqlQuery<string>(
                        "SELECT DISTINCT 来源类型 FROM fghis5..耗材出库单 WHERE 出库单号 IN (" + inClause + ")",
                        建单号参数(单号s)).ToList();

                    if (来源s.Count == 0)
                        return Json(new { success = false, msg = "选中的出库单已不存在，请重新查询" });
                    if (来源s.Any(s => s != "手工出库"))
                        return Json(new { success = false, msg = "选中的记录包含「套餐自动扣减 / 套餐退费回冲」的出库单，不能撤销" });

                    // 同一入库批次被同一张单拆成多条明细时，先按批次汇总再加回，
                    // 否则关联更新只会命中一条，数量会少加
                    db.Database.ExecuteSqlCommand(
                        @"UPDATE i SET i.剩余数量 = ISNULL(i.剩余数量, 0) + x.用量
                          FROM fghis5..耗材入库表 i
                               JOIN (SELECT 关联入库序号, SUM(领用数量) AS 用量
                                     FROM fghis5..耗材出库明细
                                     WHERE 出库单号 IN (" + inClause + @") AND 关联入库序号 IS NOT NULL
                                     GROUP BY 关联入库序号) x ON x.关联入库序号 = i.序号",
                        建单号参数(单号s));

                    var 明细 = db.Database.SqlQuery<RevokedOutboundLine>(
                        @"SELECT l.出库单号, l.关联入库序号, l.物料编码, l.耗材名称, l.规格型号, l.单位, l.批号, l.领用数量,
                                 CONVERT(varchar(10), l.到库日期, 120) AS 到库日期,
                                 CONVERT(varchar(10), l.保质期, 120) AS 保质期,
                                 i.剩余数量
                          FROM fghis5..耗材出库明细 l
                               LEFT JOIN fghis5..耗材入库表 i ON i.序号 = l.关联入库序号
                          WHERE l.出库单号 IN (" + inClause + @")
                          ORDER BY l.出库单号, l.序号",
                        建单号参数(单号s)).ToList();

                    var 单据 = db.Database.SqlQuery<MaterialOutboundHeader>(
                        @"SELECT 出库单号, CONVERT(varchar(19), 出库日期, 120) AS 出库日期, 领用人, 发料人签字, 登记人
                          FROM fghis5..耗材出库单
                          WHERE 出库单号 IN (" + inClause + ")",
                        建单号参数(单号s)).ToList();

                    db.Database.ExecuteSqlCommand(
                        "DELETE FROM fghis5..耗材出库明细 WHERE 出库单号 IN (" + inClause + ")", 建单号参数(单号s));
                    db.Database.ExecuteSqlCommand(
                        "DELETE FROM fghis5..耗材出库单 WHERE 出库单号 IN (" + inClause + ")", 建单号参数(单号s));

                    tx.Commit();

                    return Json(new
                    {
                        success = true,
                        msg = "已撤销 " + 单号s.Count + " 张出库单，" + 明细.Count + " 条明细已回到出库登记，请核对后重新保存出库",
                        lines = 明细,
                        单据 = 单据
                    });
                }
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 出库记录列表（主表+明细，按明细行展开）
        /// GET /MedicalTech/GetOutboundList?bdate=&edate=&kw=
        /// </summary>
        [HttpGet]
        public ActionResult GetOutboundList(string bdate, string edate, string kw)
        {
            try
            {
                var sql = @"SELECT h.出库单号,
                                   CONVERT(varchar(19), h.出库日期, 120) AS 出库日期,
                                   h.领用人, h.发料人签字, h.登记人,
                                   CONVERT(varchar(19), h.登记时间, 120) AS 登记时间,
                                   h.备注, h.来源类型,
                                   l.序号, l.关联入库序号, l.物料编码, l.耗材名称, l.规格型号, l.单位, l.批号, l.领用数量,
                                   CONVERT(varchar(10), l.到库日期, 120) AS 到库日期,
                                   CONVERT(varchar(10), l.保质期, 120) AS 保质期,
                                   l.备注 AS 明细备注
                            FROM fghis5..耗材出库单 h
                                 LEFT JOIN fghis5..耗材出库明细 l ON h.出库单号 = l.出库单号
                            WHERE (@bdate = '' OR h.出库日期 >= @bdate)
                              AND (@edate = '' OR h.出库日期 < DATEADD(day, 1, @edate))
                              AND (@kw = '' OR l.耗材名称 LIKE '%' + @kw + '%' OR h.领用人 LIKE '%' + @kw + '%' OR h.出库单号 LIKE '%' + @kw + '%')
                            ORDER BY h.出库日期 DESC, h.出库单号 DESC, l.序号";

                var list = db.Database.SqlQuery<OutboundRecordWithSource>(sql,
                    new SqlParameter("@bdate", string.IsNullOrWhiteSpace(bdate) ? "" : bdate.Trim()),
                    new SqlParameter("@edate", string.IsNullOrWhiteSpace(edate) ? "" : edate.Trim()),
                    new SqlParameter("@kw", string.IsNullOrWhiteSpace(kw) ? "" : kw.Trim())).ToList();

                return Json(list, JsonRequestBehavior.AllowGet);
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message }, JsonRequestBehavior.AllowGet);
            }
        }

        // ========== 套餐耗材维护 ==========

        // GET: /MedicalTech/PackageMaintain
        public ActionResult PackageMaintain()
        {
            return View();
        }

        /// <summary>
        /// 套餐列表（含耗材种类数）
        /// GET /MedicalTech/GetPackageList?name=
        /// </summary>
        [HttpGet]
        public ActionResult GetPackageList(string name)
        {
            try
            {
                var sql = @"SELECT p.序号, p.套餐名称, p.备注,
                                   ISNULL((SELECT COUNT(*) FROM fghis5..套餐耗材明细 d WHERE d.套餐ID = p.序号), 0) AS 耗材种类数
                            FROM fghis5..套餐表 p
                            WHERE @name = '' OR p.套餐名称 LIKE '%' + @name + '%'
                            ORDER BY p.序号 DESC";

                var list = db.Database.SqlQuery<PackageItem>(sql,
                    new SqlParameter("@name", (name ?? "").Trim())).ToList();

                return Json(list, JsonRequestBehavior.AllowGet);
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message }, JsonRequestBehavior.AllowGet);
            }
        }

        /// <summary>
        /// 新增/修改套餐（名称去重）
        /// POST /MedicalTech/SavePackage
        /// </summary>
        [HttpPost]
        public ActionResult SavePackage(int? 序号, string 套餐名称, string 备注)
        {
            try
            {
                套餐名称 = (套餐名称 ?? "").Trim();
                if (string.IsNullOrEmpty(套餐名称))
                    return Json(new { success = false, msg = "套餐名称不能为空" });

                var exists = db.Database.SqlQuery<int>(
                    @"SELECT COUNT(*) FROM fghis5..套餐表
                      WHERE LTRIM(RTRIM(套餐名称)) = @套餐名称 AND (@序号 IS NULL OR 序号 != @序号)",
                    new SqlParameter("@套餐名称", 套餐名称),
                    new SqlParameter("@序号", (object)序号 ?? DBNull.Value)).FirstOrDefault() > 0;
                if (exists)
                    return Json(new { success = false, msg = "已存在同名套餐" });

                int 套餐ID;
                if (序号.HasValue)
                {
                    套餐ID = 序号.Value;
                    db.Database.ExecuteSqlCommand(
                        "UPDATE fghis5..套餐表 SET 套餐名称 = @套餐名称, 备注 = @备注 WHERE 序号 = @序号",
                        new SqlParameter("@序号", 序号.Value),
                        new SqlParameter("@套餐名称", 套餐名称),
                        new SqlParameter("@备注", (object)备注 ?? DBNull.Value));
                }
                else
                {
                    套餐ID = db.Database.SqlQuery<int>(
                        @"INSERT INTO fghis5..套餐表 (套餐名称, 备注) VALUES (@套餐名称, @备注);
                          SELECT CAST(SCOPE_IDENTITY() AS INT)",
                        new SqlParameter("@套餐名称", 套餐名称),
                        new SqlParameter("@备注", (object)备注 ?? DBNull.Value)).FirstOrDefault();
                }

                return Json(new { success = true, msg = "保存成功", 套餐ID = 套餐ID });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 删除套餐（连同其耗材明细）
        /// POST /MedicalTech/DeletePackage
        /// </summary>
        [HttpPost]
        public ActionResult DeletePackage(int 序号)
        {
            try
            {
                using (var tx = db.Database.BeginTransaction())
                {
                    db.Database.ExecuteSqlCommand(
                        "DELETE FROM fghis5..套餐耗材明细 WHERE 套餐ID = @序号", new SqlParameter("@序号", 序号));
                    db.Database.ExecuteSqlCommand(
                        "DELETE FROM fghis5..套餐表 WHERE 序号 = @序号", new SqlParameter("@序号", 序号));
                    tx.Commit();
                }
                return Json(new { success = true, msg = "删除成功" });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 某套餐的耗材明细
        /// GET /MedicalTech/GetPackageMaterials?套餐ID=
        /// </summary>
        [HttpGet]
        public ActionResult GetPackageMaterials(int 套餐ID)
        {
            try
            {
                var sql = @"SELECT 序号, 套餐ID, 物料编码, 耗材名称, 规格型号, 单位, 数量, 备注
                            FROM fghis5..套餐耗材明细 WHERE 套餐ID = @套餐ID ORDER BY 序号";

                var list = db.Database.SqlQuery<PackageMaterial>(sql,
                    new SqlParameter("@套餐ID", 套餐ID)).ToList();

                return Json(list, JsonRequestBehavior.AllowGet);
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message }, JsonRequestBehavior.AllowGet);
            }
        }

        /// <summary>
        /// 保存套餐耗材明细（整单替换：删旧插新）
        /// POST /MedicalTech/SavePackageMaterials  body: { 套餐ID, lines:[{物料编码,耗材名称,规格型号,单位,数量}] }
        /// </summary>
        [HttpPost]
        public ActionResult SavePackageMaterials(int 套餐ID, List<PackageMaterial> lines)
        {
            try
            {
                var pkg = db.Database.SqlQuery<int>(
                    "SELECT COUNT(*) FROM fghis5..套餐表 WHERE 序号 = @套餐ID",
                    new SqlParameter("@套餐ID", 套餐ID)).FirstOrDefault();
                if (pkg <= 0)
                    return Json(new { success = false, msg = "套餐不存在" });

                using (var tx = db.Database.BeginTransaction())
                {
                    db.Database.ExecuteSqlCommand(
                        "DELETE FROM fghis5..套餐耗材明细 WHERE 套餐ID = @套餐ID",
                        new SqlParameter("@套餐ID", 套餐ID));

                    if (lines != null)
                    {
                        foreach (var l in lines)
                        {
                            if (string.IsNullOrWhiteSpace(l.物料编码)) continue;
                            if (l.数量 == null || l.数量 <= 0) continue;

                            db.Database.ExecuteSqlCommand(
                                @"INSERT INTO fghis5..套餐耗材明细 (套餐ID, 物料编码, 耗材名称, 规格型号, 单位, 数量, 备注)
                                  VALUES (@套餐ID, @物料编码, @耗材名称, @规格型号, @单位, @数量, @备注)",
                                new SqlParameter("@套餐ID", 套餐ID),
                                new SqlParameter("@物料编码", (object)l.物料编码 ?? DBNull.Value),
                                new SqlParameter("@耗材名称", (object)l.耗材名称 ?? DBNull.Value),
                                new SqlParameter("@规格型号", (object)l.规格型号 ?? DBNull.Value),
                                new SqlParameter("@单位", (object)l.单位 ?? DBNull.Value),
                                new SqlParameter("@数量", l.数量.Value),
                                new SqlParameter("@备注", (object)(string.IsNullOrWhiteSpace(l.备注) ? "固定消耗" : l.备注) ?? DBNull.Value));
                        }
                    }

                    tx.Commit();
                }

                return Json(new { success = true, msg = "保存成功" });
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }

        /// <summary>
        /// 手动触发套餐自动扣减
        /// POST /MedicalTech/RunPackageAutoDeductManual  bdate/edate=yyyy-MM-dd
        /// </summary>
        [HttpPost]
        public ActionResult RunPackageAutoDeductManual(string bdate, string edate)
        {
            try
            {
                var b = DateTime.Parse(bdate ?? DateTime.Today.ToString("yyyy-MM-dd"));
                var e = DateTime.Parse(edate ?? DateTime.Today.ToString("yyyy-MM-dd"));
                var sum = PackageAutoDeductService.Run(b, e, GetCurrentUserName());
                return Json(sum);
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return Json(new { success = false, msg = inner.Message });
            }
        }
    }
}
