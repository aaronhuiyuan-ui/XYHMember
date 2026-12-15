using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Data.Entity;
using System.Linq;
using System.Web;
using XYHMember.Models;

namespace XYHMember.Context
{
    public class XYHDbContext:DbContext
    {
        protected override void OnModelCreating(DbModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // 明确指定 XYHUser 实体映射到 "XYHUser" 表
            modelBuilder.Entity<XYHUserEntity>().ToTable("XYHUser");
            modelBuilder.Entity<MedicalTechRegistration>().ToTable("医技登记表");
            modelBuilder.Entity<MedicalTechExecution>().ToTable("医技执行记录表");
        }

        public XYHDbContext() : base("name=XYHdb")
        {
            // 可以在这里配置数据库上下文的其他设置，例如关闭自动检测更改
            this.Configuration.AutoDetectChangesEnabled = false;
        }


        public DbSet<XYHUserEntity> Users { get; set; }
        public DbSet<MS_BRZH> MS_BRZH { get; set; }
        public DbSet<Models.MS_SZMX> MS_SZMX { get; set; }
        public DbSet<MedicalTechRegistration> MedicalTechRegistrations { get; set; }
        public DbSet<MedicalTechExecution> MedicalTechExecutions { get; set; }
        public DbSet<MedicalTechStaff> MedicalTechStaffs { get; set; }
        public DbSet<MedicalTechDefaultCount> MedicalTechDefaultCounts { get; set; }
        public DbSet<PrescriptionResultCache> PrescriptionResultCaches { get; set; }

    }

    public class XYHUserEntity
    {
        [Key]
        public int UserId { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }
        public string JobNumber { get; set; }
        public string Name { get; set; }
        // ...其他属性...
    }


    public class MS_SZMX
    {
        [Key]
        public decimal 序号 { get; set; }
        public decimal 门诊号 { get; set; }
        public string 姓名 { get; set; }
        public decimal 借方金额 { get; set; }
        public decimal 贷方金额 { get; set; }
        public string 操作工号 { get; set; }
        public DateTime 操作日期 { get; set; }
        public string 备注 { get; set; }
        public string 折扣金额 { get; set; }
        public string 关联销售 { get; set; }
        // ...其他属性...
    }

    public class PatientInfo
    {
        public int PID { get; set; }
        public int 门诊号 { get; set; }
        public string 姓名 { get; set; }
        public string 性别 { get; set; }
        public string 身份证号 { get; set; }
        public string 联系手机 { get; set; }
        public decimal 余额 { get; set; }
        public string 是否开卡 { get; set; }
    }

    public class Member
    {
        public int PID { get; set; }
        public int 门诊号 { get; set; }
        public string 姓名 { get; set; }
        public string 性别 { get; set; }
        public string 身份证号 { get; set; }
        public string 联系手机 { get; set; }
        public decimal 余额 { get; set; }
    }

    public class MemberPay
    {
        public int 门诊号 { get; set; }
        public int PID { get; set; }
        public decimal 支付金额 { get; set; }
        public string 支付方式 { get; set; }
        public string 备注 { get; set; }
        public string 折扣金额 { get; set; }
        public string 关联销售 { get; set; }
    }

    // ===== 抵扣券管理 =====

    // 抵扣券主表：hisdata..抵扣券表
    public class DeductionVoucher
    {
        public int 序号 { get; set; }
        public string 券码 { get; set; }
        public int PID { get; set; }
        public string 门诊号 { get; set; }
        public string 姓名 { get; set; }
        public string 手机 { get; set; }
        public decimal 券面额 { get; set; }
        public decimal 已用金额 { get; set; }
        public string 状态 { get; set; }
        public string 支付方式 { get; set; }
        public string 发券工号 { get; set; }
        public DateTime 发券时间 { get; set; }
        public string 作废工号 { get; set; }
        public DateTime? 作废时间 { get; set; }
        public string 备注 { get; set; }
    }

    // 抵扣券流水：hisdata..抵扣券流水表
    public class DeductionVoucherDetail
    {
        public int 流水号 { get; set; }
        public int 券序号 { get; set; }
        public string 券码 { get; set; }
        public string 类型 { get; set; }
        public decimal 发生金额 { get; set; }
        public decimal 券余额 { get; set; }
        public string 门诊号 { get; set; }
        public string 姓名 { get; set; }
        public string 操作工号 { get; set; }
        public DateTime 操作时间 { get; set; }
        public string 备注 { get; set; }
        public int? 关联结帐ID { get; set; }
        public string 关联发票号 { get; set; }
    }

    // 发券时选择的病人（fghis5..系统_病人基本信息表 + 是否已发券）
    public class VoucherPatient
    {
        public int PID { get; set; }
        public string 门诊号 { get; set; }
        public string 姓名 { get; set; }
        public string 性别 { get; set; }
        public string 身份证号 { get; set; }
        public string 联系手机 { get; set; }
        public string 是否已发券 { get; set; }
    }

    // 抵扣券费用明细汇总
    public class VoucherSummary
    {
        public int 发券张数 { get; set; }
        public decimal 发券金额 { get; set; }
        public int 作废张数 { get; set; }
        public decimal 作废金额 { get; set; }
        public int 未使用张数 { get; set; }
        public decimal 未使用金额 { get; set; }
    }


    //日报表
    public class DailyReports
    {
        public int? 就诊ID { get; set; }
        public int? PID { get; set; }
        public int? 门诊号 { get; set; }
        public string 姓名 { get; set; }
        public string 出生日期 { get; set; }
        public string 身份证号 { get; set; }
        public string 来源 { get; set; }
        public int? 结帐ID { get; set; }
        public string 结帐日期 { get; set; }
        public string 结帐时间 { get; set; }
        public int? 发票状态 { get; set; }
        public string 类别 { get; set; }
        public string 操作工号 { get; set; }
        public string 关联销售 { get; set; }
        public string 接诊医生 { get; set; }
        public decimal? 总金额 { get; set; } 
        public decimal? 诊查费 { get; set; }
        public decimal? 材料费 { get; set; }
        public decimal? 检查费 { get; set; }
        public decimal? 检验费 { get; set; }
        public decimal? 治疗费 { get; set; }
        public decimal? 中草药 { get; set; }
        public decimal? 工艺品 { get; set; }
        public decimal? 理疗费 { get; set; }
        public decimal? 加工费 { get; set; }
        public decimal? 辨证论治费 { get; set; }
        public decimal? 现金 { get; set; }
        public decimal? POS { get; set; }
        public decimal? 储值卡 { get; set; }
        public decimal? 折扣 { get; set; }
        public decimal? 微信 { get; set; }
        public decimal? 支付宝 { get; set; }
        public decimal? 银行卡 { get; set; }
        public decimal? 实际支付 { get; set; }
        public string 折扣比例 { get; set; }
        public string 备注 { get; set; }

    }

    //日报表「修改」弹框：按结帐ID 取到的默认值
    public class DailyReportEditInfo
    {
        public int 结帐ID { get; set; }
        public string 类别 { get; set; }
        public string 关联销售 { get; set; }
        public string 备注 { get; set; }
    }

    //支付表行：日报表「修改」弹框逐条列出，备注直接给原文、不做标记解析
    public class PaymentNoteRow
    {
        public int 流水号 { get; set; }
        public int 支付方式 { get; set; }
        public string 备注 { get; set; }
    }

    //弹框保存时回传的单条支付记录
    public class PaymentNoteEdit
    {
        public int 流水号 { get; set; }
        public int 支付方式 { get; set; }
        public string 备注 { get; set; }
    }

    //各科室查询
    public  class Departments
    {
        public string 结帐日期 { get; set; }
        public string 科室名称 { get; set; }
        public decimal 科室总金额 { get; set; }
    }


    //各医生查询
    public class DoctorInfos
    {
        public string 结帐日期 { get; set; }
        public string 接诊医生 { get; set; }
        public decimal? 总金额 { get; set; }
        public decimal? 诊查费 { get; set; }
        public decimal? 材料费 { get; set; }
        public decimal? 检查费 { get; set; }
        public decimal? 检验费 { get; set; }
        public decimal? 治疗费 { get; set; }
        public decimal? 中草药 { get; set; }
        public decimal? 工艺品 { get; set; }
        public decimal? 理疗费 { get; set; }
        public decimal? 加工费 { get; set; }
        public decimal? 辨证论治费 { get; set; }
        public decimal? 现金 { get; set; }
        public decimal? POS { get; set; }
        public decimal? 储值卡 { get; set; }
        public decimal? 折扣 { get; set; }
        public decimal? 微信 { get; set; }
        public decimal? 支付宝 { get; set; }
        public decimal? 银行卡 { get; set; }
        public decimal? 实际支付 { get; set; }
    }

    //药品
    public  class Medicaments
    {
        public int 药品ID { get; set; }
        public int 药品通用ID { get; set; }
        public string 药品通用名 { get; set; }
        public string 药品名称 { get; set; }
        public string 商品编号 { get; set; }
        public string 新医保编码 { get; set; }
        public string 折后比例 { get; set; }
        public decimal? 基本零售价 { get; set; }
        public decimal? 常规批发价 { get; set; }
        public decimal? 采购价 { get; set; }
        public decimal? 数量 { get; set; }
        public decimal? 总售价 { get; set; }
        public decimal? 总批发价 { get; set; }
        public decimal? 总成本 { get; set; }
    }


    //接诊明细
    public class JZMX
    {
        public int 就诊ID { get; set; }
        public string 交易卡号 { get; set; }
        public string 姓名 { get; set; }
        public string 接诊医生工号 { get; set; }
        public string 接诊医生姓名 { get; set; }

    }


    //导出excel
    public class ExportData
    {
        public List<string> Headers { get; set; }
        public List<List<object>> Rows { get; set; }
    }

    //项目报表
    public class Manners
    {
        public string 项目名称 { get; set; }
        public decimal? 单价 { get; set; }
        public decimal? 数量 { get; set; }
        public decimal? 金额 { get; set; }
    }

    //体检病人信息
    public class HealthExamPatient
    {
        public string 体检号 { get; set; }
        public string 姓名 { get; set; }
        public string 身份证号 { get; set; }
        public string 电话 { get; set; }
        public string 住址 { get; set; }
        public string 门诊号 { get; set; }
        public string 检查日期 { get; set; }
    }

    public class SavedPatient
    {
        public string 门诊号 { get; set; }
        public string 姓名 { get; set; }
        public string 身份证号 { get; set; }
        public string 电话 { get; set; }
        public string 创建时间 { get; set; }
    }

    public class PidMapping
    {
        public string 身份证号 { get; set; }
        public int PID { get; set; }
    }

    //门诊发药查询
    public class PharmacyDispensing
    {
        public int? 结帐ID { get; set; }
        public int? 处方ID { get; set; }
        public int? 门诊号 { get; set; }
        public string 姓名 { get; set; }
        public string 开方日期 { get; set; }
        public string 开方时间 { get; set; }
        public string 医生工号 { get; set; }
        public string 医生姓名 { get; set; }
        public int? 草药帖数 { get; set; }
        public decimal? 总金额 { get; set; }
        public string 发票状态 { get; set; }
    }

    //发药预览-处方头
    public class DispenseHeaderResult
    {
        public string orgcode { get; set; }
        public string customercode { get; set; }
        public string checkcode { get; set; }
        public int 处方ID { get; set; }
        public string outcfcode { get; set; }
        public string outcfsn { get; set; }
        public string department { get; set; }
        public string jyyq { get; set; }
        public string jynum { get; set; }
        public string zgyq { get; set; }
        public string cftype { get; set; }
        public int? agentnum { get; set; }
        public int? bags { get; set; }
        public int? packagenum { get; set; }
        public string patient { get; set; }
        public string age { get; set; }
        public string jyplan { get; set; }
        public string sex { get; set; }
        public string ispregnancy { get; set; }
        public string telephone { get; set; }
        public string deliveryaddr { get; set; }
        public string client { get; set; }
        public string remark { get; set; }
        public string billdate { get; set; }
        public string doctor { get; set; }
        public string patientcode { get; set; }
        public string customername { get; set; }
        public int? sendmethod { get; set; }
        public string totalprice { get; set; }
        public string diagnosis { get; set; }
        public string medicalno { get; set; }
        public string hcysource { get; set; }
        public string expresstradeno { get; set; }
        public string birthdate { get; set; }
        public string recipelurl { get; set; }
        public string recipelurltype { get; set; }
        public string paymethod { get; set; }
        public string medicalhistory { get; set; }
        public string bringbackflag { get; set; }
        public string isurgent { get; set; }
        public string iscopy { get; set; }
    }

    //发药预览-处方明细
    public class DispenseDetailResult
    {
        public int 处方ID { get; set; }
        public string goodscode { get; set; }
        public string goodsname { get; set; }
        public string dosage { get; set; }
        public string tpyq { get; set; }
        public string goodsspec { get; set; }
        public string goodsunit { get; set; }
        public string manufacturer { get; set; }
    }

    //分页
    public class PaginationModel<T>
    {
        public List<T> Items { get; set; }
        public int CurrentPage { get; set; }
        public int PageSize { get; set; }
        public int TotalItems { get; set; }
        public int TotalPages { get; set; }
    }

    //确认发药页面视图模型
    public class DispensingConfirmViewModel
    {
        public DispenseHeaderResult Header { get; set; }
        public List<DispenseDetailResult> Details { get; set; }
    }

    //已发药查询记录
    public class DispensedRecord
    {
        public int 处方ID { get; set; }
        public string 病人姓名 { get; set; }
        public string 处方日期 { get; set; }
        public string outcfcode_original { get; set; }
        public string 发药人工号 { get; set; }
        public string 发药人姓名 { get; set; }
        public DateTime? 发药时间 { get; set; }
        public int? 发药状态 { get; set; }
        public string 发药日期 { get; set; }
        public string 发票状态 { get; set; }
        public string 收货人 { get; set; }
        public string 收货电话 { get; set; }
        public string 收货地址 { get; set; }
    }

    //退药查询参数
    public class DispenseCancelInfo
    {
        public string outcfcode { get; set; }
        public string customercode { get; set; }
        public string checkcode { get; set; }
        public string billdate { get; set; }
    }

    //医技登记
    public class MedicalTechRegistration
    {
        [Key]
        public int 登记ID { get; set; }
        public string 流水号 { get; set; }
        public int? 门诊号 { get; set; }
        public int? 就诊ID { get; set; }
        public string 病人姓名 { get; set; }
        public string 项目名称 { get; set; }
        public int? 总次数 { get; set; }
        public DateTime? 登记时间 { get; set; }
        public string 登记人工号 { get; set; }
        public string 执行人工号 { get; set; }
        public string 执行人姓名 { get; set; }
        public string 执行人岗位 { get; set; }
        public decimal? 提成金额 { get; set; }
    }

    //医技执行记录
    public class MedicalTechExecution
    {
        [Key]
        public int 执行ID { get; set; }
        public int 登记ID { get; set; }
        public int 本次次数 { get; set; }
        public DateTime? 执行时间 { get; set; }
        public string 执行人工号 { get; set; }
        public string 执行人姓名 { get; set; }
        public string 岗位 { get; set; }
        public string 备注 { get; set; }
        public string delete_flag { get; set; }
    }

    //医技执行人员信息
    public class MedicalTechStaff
    {
        [Key]
        public int 序号 { get; set; }
        public string 工号 { get; set; }
        public string 姓名 { get; set; }
        public string 岗位 { get; set; }
        public string 备注 { get; set; }
    }

    //医技项目默认次数
    public class MedicalTechDefaultCount
    {
        [Key]
        public int 序号 { get; set; }
        public string 项目ID { get; set; }   // 项目ID（项目编码，可空）
        public string 项目名称 { get; set; }
        public int 默认总次数 { get; set; }
    }

    //医技项目操作人员提成（项目ID/名称 + 套餐名称(可空=通用) + 岗位）
    public class MedicalTechCommission
    {
        [Key]
        public int 序号 { get; set; }
        public string 套餐名称 { get; set; }
        public string 项目ID { get; set; }
        public string 项目名称 { get; set; }
        public string 岗位 { get; set; }
        public decimal? 提成比例 { get; set; }
    }

    //HIS收费明细查询结果（医技登记页面用）
    public class MedicalTechChargeItem
    {
        public int? 结帐ID { get; set; }
        public int? 门诊号 { get; set; }
        public string 姓名 { get; set; }
        public int? 就诊ID { get; set; }
        public int? 处方ID { get; set; }
        public string 日期 { get; set; }
        public string 时间 { get; set; }
        public string 套餐名称 { get; set; }
        public int? 项目ID { get; set; }
        public string 项目名称 { get; set; }
        public decimal? 单价 { get; set; }
        public decimal? 数量 { get; set; }
        public decimal? 金额 { get; set; }
        public decimal? 实收金额 { get; set; }
        public decimal? 已执行金额 { get; set; }
        public decimal? 未执行金额 { get; set; }
        public decimal? 提成金额 { get; set; }
        public string 执行人 { get; set; }
        public string 默认执行人工号 { get; set; }
        public string 默认执行人姓名 { get; set; }
        public string 默认执行人岗位 { get; set; }
        public int? 登记ID { get; set; }
        public int? 总次数 { get; set; }
        public int? 已执行次数 { get; set; }
        public string 是否结束 { get; set; }
        public string 来源 { get; set; }
        public string 开单医生 { get; set; }
        public string 开单时间 { get; set; }
    }

    //处方结果本地缓存
    public class PrescriptionResultCache
    {
        [Key]
        public int 序号 { get; set; }
        public string outcfcode { get; set; }
        public string billdate { get; set; }
        public string json_data { get; set; }
        public DateTime? 查询时间 { get; set; }
    }

    //收费药品明细（用于核对）
    public class BillingDrugItem
    {
        public int 处方ID { get; set; }
        public string 日期 { get; set; }
        public string 发药日期 { get; set; }      // 门诊_发药信息表.发药时间；未发药为 NULL
        public string 病人姓名 { get; set; }
        public string 项目ID { get; set; }
        public string 药品编码 { get; set; }
        public string 项目名称 { get; set; }
        public decimal? 单价 { get; set; }
        public decimal? 数量 { get; set; }
        public decimal? 金额 { get; set; }
    }

    //发药信息表JSON记录（用于核对）
    public class DispenseJsonRecord
    {
        public int 处方ID { get; set; }
        public string content_json { get; set; }
    }

    //发药明细（JSON解析用）
    public class DispenseDetailItem
    {
        public string goodsname { get; set; }
        public string dosage { get; set; }
        public string goodsid { get; set; }
        public string goodscode { get; set; }
        public string goodsspec { get; set; }
        public string goodsunit { get; set; }
        public decimal? price { get; set; }
    }

    //发药信息（JSON解析结果）
    public class DispenseInfo
    {
        public string Patient { get; set; }
        public int? Agentnum { get; set; }
        public List<DispenseDetailItem> Items { get; set; }
    }

    //药品明细核对结果
    public class DrugDetailCompareItem
    {
        public string 来源 { get; set; }         // "收费" 或 "发药"
        public int 处方ID { get; set; }
        public string 日期 { get; set; }         // 收费日期
        public string 发药日期 { get; set; }     // 发药时间；未发药为空
        public string 病人姓名 { get; set; }
        public string 项目ID { get; set; }
        public string 收费药品编码 { get; set; }          // 代码_药品基本信息表.注册商标
        public string 项目名称 { get; set; }
        public decimal? 单价 { get; set; }
        public decimal? 收费数量 { get; set; }
        public decimal? 金额 { get; set; }              // 收费: 单价×数量
        public string 发药药品编码 { get; set; }          // 发药 sellKpMxVos[].goodscode
        public string 饮片名称 { get; set; }
        public string 饮片用量 { get; set; }
        public int? 剂数 { get; set; }
        public decimal? 发药单价 { get; set; }           // 发药JSON里的价格
        public decimal? 计算数量 { get; set; }           // 用量×剂数
        public decimal? 处方金额 { get; set; }           // 单价×用量×剂数
        public decimal? 折扣 { get; set; }               // 固定折扣率（如 0.6）
        public decimal? 结算金额 { get; set; }           // 发药金额×折扣
        public string 是否一致 { get; set; }
    }

    //药品汇总信息核对（按药品编码汇总，一行一个药品）
    public class DrugSummaryCompareItem
    {
        public string 药品编码 { get; set; }
        public string 药品名称 { get; set; }
        public decimal? 收费数量 { get; set; }           // 收费数量合计
        public decimal? 收费金额 { get; set; }           // 收费金额合计
        public decimal? 发药总用量 { get; set; }          // 发药总用量合计（用量×剂数）
        public decimal? 发药金额 { get; set; }           // 发药金额合计
        public decimal? 结算金额 { get; set; }           // 结算金额合计
        public string 一致 { get; set; }                 // 收费数量==发药总用量 ? 一致 : 不一致
    }

    //加工费及快递费核对结果（一行一个处方）
    public class FeeDetailCompareItem
    {
        public int 处方ID { get; set; }
        public string 日期 { get; set; }          // yyyy-MM-dd（收费日期）
        public string 发药日期 { get; set; }      // 发药时间；未发药为空
        public string 病人姓名 { get; set; }
        public string 煎药要求 { get; set; }        // 原始途径（煎药/浓缩/合煎/丸剂/粉剂/膏方/草药/其他）
        public string 加工方式 { get; set; }       // 由 煎药要求 映射：代煎/浓汤/合煎颗粒/浓缩蜜丸/打粉/膏方/代配/其他
        public int? 剂数 { get; set; }            // 医生_处方明细.草药帖数
        public decimal? 饮片重量 { get; set; }    // 整方总量 g = Σ(数量×帖数)
        public decimal? 免费重量 { get; set; }    // 川贝母/三七 重量 g（打粉用）
        public decimal? 收费加工费 { get; set; }  // Σ(类别99 金额)
        public decimal? 应收加工费 { get; set; }  // 按规则算
        public decimal? 收费快递费 { get; set; }  // Σ(类别91 金额) = 辨证论治费
        public decimal? 应收快递费 { get; set; }  // 10 × 快递数（免邮=0）
        public bool 免邮 { get; set; }            // 快递地址含"前滩国际" → 免邮
        public string 是否一致 { get; set; }
    }

    //加工费及快递费汇总核对结果（一行一个加工方式）
    public class FeeSummaryCompareItem
    {
        public string 加工方式 { get; set; }   // 由 煎药要求 映射
        public string 煎药要求 { get; set; }    // 原始途径
        public int 处方数 { get; set; }
        public int 贴数 { get; set; }              // Σ 剂数
        public decimal? 总用量 { get; set; }       // Σ 饮片重量(g)
        public decimal? 免费重量 { get; set; }     // Σ 免费重量(g)
        public decimal? 收费加工费 { get; set; }  // Σ(类别99 金额)
        public decimal? 应收加工费 { get; set; }  // Σ 应收加工费
        public decimal? 收费快递费 { get; set; }  // Σ(类别91 金额)
        public decimal? 应收快递费 { get; set; }  // Σ 应收快递费（免邮=0）
        public int 免邮数 { get; set; }            // 免邮处方数
    }

    //上海真仁堂统计汇总（导入到OA用，表在 fghis5）
    public class ZhenRenTangStat
    {
        public int 序号 { get; set; }
        public string 月份 { get; set; }        // yyyy-MM
        public string 开始日期 { get; set; }     // yyyy-MM-dd（导入时写入）
        public string 结束日期 { get; set; }     // yyyy-MM-dd（导入时写入）
        public decimal 应付加工费 { get; set; }  // 加工费及快递费汇总页导入
        public decimal 应付快递费 { get; set; }  // 加工费及快递费汇总页导入
        public decimal 应付药品费 { get; set; }  // 药品汇总信息核对页导入（结算金额按月合计，3位）
        public DateTime? 导入时间 { get; set; }
        public decimal 应付总金额 { get; set; }  // = 应付加工费 + 应付快递费 + 应付药品费（导入时重算）
    }

    //处方对应关系修正（待修处方：发票状态2 但 处方结果本地表 无记录，含加工费/快递费）
    public class UnmatchedPrescription
    {
        public int 处方ID { get; set; }
        public string 日期 { get; set; }        // yyyy-MM-dd（收费日期）
        public string 姓名 { get; set; }
        public int? 门诊号 { get; set; }
        public decimal? 收费加工费 { get; set; }
        public decimal? 收费快递费 { get; set; }
        public int? 候选原处方ID { get; set; }   // 自动推荐的复制来源（同门诊号退费原票）
        public string 候选原处方日期 { get; set; }
    }

    //金蝶EAS耗材入库（跨Oracle库查询用）
    public class MaterialInboundItem
    {
        public string ckrq { get; set; }   // 入库日期 yyyy-MM-dd HH:mm
        public string ckdh { get; set; }   // 单号
        public string ckmc { get; set; }   // 仓库
        public string wlbm { get; set; }   // 物料编码
        public string wlmc { get; set; }   // 物料名称
        public string gg { get; set; }     // 规格
        public string cdbm { get; set; }   // 辅助属性编码
        public string cdmc { get; set; }   // 辅助属性名称
        public string ph { get; set; }     // 批号
        public string xq { get; set; }     // 有效期 yyyy-MM-dd
        public string dw { get; set; }     // 单位
        public decimal? sl { get; set; }   // 数量
        public string ckr { get; set; }    // 入库人
        public string wllb { get; set; }   // 物料类别
        public bool 已审核 { get; set; }   // 是否已审核落库（页面标记用）
    }

    //本地耗材入库表（审核落库后）
    public class LocalMaterialInbound
    {
        public int 序号 { get; set; }
        public string 入库日期 { get; set; }
        public string 单号 { get; set; }
        public string 仓库 { get; set; }
        public string 物料编码 { get; set; }
        public string 物料名称 { get; set; }
        public string 规格 { get; set; }
        public string 产地编码 { get; set; }
        public string 产地名称 { get; set; }
        public string 批号 { get; set; }
        public string 有效期 { get; set; }
        public string 单位 { get; set; }
        public decimal? 数量 { get; set; }
        public string 入库人 { get; set; }
        public string 物料类别 { get; set; }
        public string 审核时间 { get; set; }
        public string 审核人 { get; set; }
        public string 状态 { get; set; }
        public decimal? 剩余数量 { get; set; }
    }

    //耗材出库单（主表）
    public class MaterialOutboundHeader
    {
        public string 出库单号 { get; set; }
        public string 出库日期 { get; set; }
        public string 领用人 { get; set; }
        public string 发料人签字 { get; set; }
        public string 登记人 { get; set; }
        public string 登记时间 { get; set; }
        public string 备注 { get; set; }
    }

    //耗材出库明细（从表，一单多条）
    public class MaterialOutboundLine
    {
        public int 序号 { get; set; }
        public string 出库单号 { get; set; }
        public int? 关联入库序号 { get; set; }
        public string 物料编码 { get; set; }
        public string 耗材名称 { get; set; }
        public string 规格型号 { get; set; }
        public string 单位 { get; set; }
        public string 批号 { get; set; }
        public decimal? 领用数量 { get; set; }
        public string 到库日期 { get; set; }
        public string 保质期 { get; set; }
    }

    //耗材出库列表（主表+明细平铺，查询展示用）
    public class MaterialOutboundRecord
    {
        public string 出库单号 { get; set; }
        public string 出库日期 { get; set; }
        public string 领用人 { get; set; }
        public string 发料人签字 { get; set; }
        public string 登记人 { get; set; }
        public string 登记时间 { get; set; }
        public string 备注 { get; set; }
        public int 序号 { get; set; }
        public int? 关联入库序号 { get; set; }
        public string 物料编码 { get; set; }
        public string 耗材名称 { get; set; }
        public string 规格型号 { get; set; }
        public string 单位 { get; set; }
        public string 批号 { get; set; }
        public decimal? 领用数量 { get; set; }
        public string 到库日期 { get; set; }
        public string 保质期 { get; set; }
    }

    //耗材出库列表（主表+明细平铺 + 来源类型 + 明细备注，查询展示用）
    public class OutboundRecordWithSource : MaterialOutboundRecord
    {
        public string 来源类型 { get; set; }
        public string 明细备注 { get; set; }
    }

    //撤销出库返回给页面、回填「出库登记」用（明细 + 回加后的剩余数量）
    public class RevokedOutboundLine
    {
        public string 出库单号 { get; set; }
        public int? 关联入库序号 { get; set; }
        public string 物料编码 { get; set; }
        public string 耗材名称 { get; set; }
        public string 规格型号 { get; set; }
        public string 单位 { get; set; }
        public string 批号 { get; set; }
        public decimal? 领用数量 { get; set; }
        public string 到库日期 { get; set; }
        public string 保质期 { get; set; }
        public decimal? 剩余数量 { get; set; }
    }

    //套餐表（后台维护：套餐名称与 HIS 门诊_收费明细表.套餐名称 一致）
    public class PackageItem
    {
        public int 序号 { get; set; }
        public string 套餐名称 { get; set; }
        public string 备注 { get; set; }
        public int 耗材种类数 { get; set; }
    }

    //套餐耗材明细（每个套餐消耗哪些耗材、各多少）
    public class PackageMaterial
    {
        public int 序号 { get; set; }
        public int 套餐ID { get; set; }
        public string 物料编码 { get; set; }
        public string 耗材名称 { get; set; }
        public string 规格型号 { get; set; }
        public string 单位 { get; set; }
        public decimal? 数量 { get; set; }
        public string 备注 { get; set; }
    }

    //医技执行记录查询
    public class ExecutionRecordQuery
    {
        public int 登记ID { get; set; }
        public string 执行时间 { get; set; }
        public string 病人姓名 { get; set; }
        public string 项目名称 { get; set; }
        public string 套餐名称 { get; set; }
        public int 本次执行次数 { get; set; }
        public decimal? 数量 { get; set; }
        public int? 默认次数 { get; set; }
        public int? 总次数 { get; set; }
        public int 最新本次次数 { get; set; }
        public decimal? 本次执行金额 { get; set; }
        public decimal? 操作人提成 { get; set; }
        public string 执行人姓名 { get; set; }
        public string 岗位 { get; set; }
        public string 备注 { get; set; }
    }
}