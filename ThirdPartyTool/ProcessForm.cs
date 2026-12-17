using BLogicSystems.Merchant.PAXClient;
using BLogicSystems.Merchant.PAXTerminalHelper;
using BLogicSystems.XPos.DTO;
using BLogicSystems.XPos.SharedModule.Models;
using BLogicSystems.XPos.Utilites;
using BLogicSystems.XPos.Utilites.Logging;
using BLogicSystems.XPos.XPOSReports;
using Dapper;
using DevExpress.XtraReports.UI;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using ThirdPartyTool.Dialog;
using ThirdPartyTool.Models;
using ThirdPartyTool.SaleReceipt;

namespace ThirdPartyTool
{
    public enum ServiceChargeType
    {
        ManualServiceFee,
        AreaServiceFee,
        AutoServiceFee,
        PartyServiceFee,
        SVCFee,
        CashDiscount
    }

    public enum ProcessNameEnum
    {
        None,
        GetReceiptTemplateByTicketNumber = 1,
        AddTipByTokenReceipt = 2,
        AddTipForPaymentDetail = 3,
        SettleBatchOffline = 4,
        EmployeeView_GetEmployeeInfos = 5,
        GetRemainingBatch = 6,
        ProcessSyncRoleForEmployee = 7,
        CloseReceipt = 8,
        HotFix_UpgradeTaxForTicket = 9,
        HotFix_UpdownTaxForTicket = 10,
        ReSyncItemType,
        EmployeePaycor_GetEmployees,
        EmployeePaycor_GetEmployeesFromPaycor,
        SaleReceipt_RefundFullAmount,
        GetReceiptTemplateBySaleReceiptID,
        VoidReceipt,
        CancelReceipt,
        RefundTicket,
        SettleBatchOfflineByMerchantID,
        PartialRefundItems,
        UpdateServiceChargeBySaleReceiptID,
        ViewShifts,
        UpdateShift,
        AddSpecialItem,
        RestoreVoidedTicket,
        ApplyTokenCharge
    }
    public partial class ProcessForm : Form
    {
        private bool ExistFinalGratuityInSaleReceipts = false;
        private bool ExistSVCFeeTaxAmountInSaleReceipts = false;
        private bool ExistServiceFeeTaxAmountInSaleReceipts = false;

        private DataTable CurrentTableInDatabaseBLogicPOS7 = null;
        public DataTable DataTableReturn = null;
        public DataSet DataSetReturn = null;
        BatchStatus batch = new BatchStatus();
        public decimal GetReceiptTemplateByTicketNumber_TotalAmount = 0;
        public bool GetReceiptTemplateByTicketNumber_Include_VOID_CLOSE_REFUND_OPER = false;
        public XtraReport ReceiptTemplate = null;
        private BackgroundWorker backgroundWorker;
        public ProcessNameEnum CurrentProcessName = ProcessNameEnum.None;
        public bool IsSuccess = false;
        public string ErrorMessage = string.Empty;

        private decimal AddTipForPaymentDetail_Gratuity = 0;

        public DateTime EmployeeView_StartDate;
        public DateTime EmployeeView_EndDate;
        public int EmployeeView_EmployeeID;
        public int EmployeeView_RolesID;

        public DateTime Item_StartDate;
        public DateTime Item_EndDate;

        public string SaleReceiptID = string.Empty;
        public string SaleReceiptNumber = string.Empty;
        private string SaleReceiptPaymentDetailID = string.Empty;

        public string TokenSaleReceiptID = string.Empty;
        public string TokenSaleReceiptNumber = string.Empty;

        public string MerchantID = string.Empty;
        public string BatchID = string.Empty;

        public RequestModel requestModel = new RequestModel();

        /// <summary>Transaction of the Dapper-based action in progress (Update service charges); every Dapper call joins it.</summary>
        private SqlTransaction dapperTx;

        public ProcessForm()
        {
            InitializeComponent();

            backgroundWorker = new BackgroundWorker();
            backgroundWorker.DoWork += BackgroundWorker_DoWork;
            backgroundWorker.RunWorkerCompleted += BackgroundWorker_RunWorkerCompleted;

            this.Load += ProcessForm_Load;
        }

        public void InitGetReceiptTemplate(string ticketNumber, bool allStatus = false)
        {
            CurrentProcessName = ProcessNameEnum.GetReceiptTemplateByTicketNumber;
            this.SaleReceiptNumber = ticketNumber;
        }

        public void InitAddTipByTokenReceipt(string saleReceiptID, string saleReceiptNumber, string tokenSaleReceiptID, string tokenSaleReceiptNumber)
        {
            CurrentProcessName = ProcessNameEnum.AddTipByTokenReceipt;
            this.SaleReceiptID = saleReceiptID;
            this.SaleReceiptNumber = saleReceiptNumber;
            this.TokenSaleReceiptID = tokenSaleReceiptID;
            this.TokenSaleReceiptNumber = tokenSaleReceiptNumber;
        }

        public void InitGetRemainingBatch()
        {
            CurrentProcessName = ProcessNameEnum.GetRemainingBatch;
        }

        public void InitSettleBatchOffline()
        {
            CurrentProcessName = ProcessNameEnum.SettleBatchOffline;
        }

        public void InitAddTipForPaymentDetail(string saleReceiptID, string saleReceiptPaymentDetailID, decimal gratuity)
        {
            CurrentProcessName = ProcessNameEnum.AddTipForPaymentDetail;
            this.SaleReceiptID = saleReceiptID;
            this.SaleReceiptPaymentDetailID = saleReceiptPaymentDetailID;
            this.AddTipForPaymentDetail_Gratuity = gratuity;
        }

        private void ProcessForm_Load(object sender, EventArgs e)
        {
            switch (CurrentProcessName)
            {
                case ProcessNameEnum.UpdateServiceChargeBySaleReceiptID:
                case ProcessNameEnum.ViewShifts:
                case ProcessNameEnum.UpdateShift:
                    Task.Run(() => StartProcess());
                    break;
                default:
                    backgroundWorker.RunWorkerAsync();
                    break;
            }
        }

        /// <summary>Actions that run as one transaction and write their own complete audit row.</summary>
        private static bool WritesOwnAudit(ProcessNameEnum process)
        {
            switch (process)
            {
                case ProcessNameEnum.PartialRefundItems:
                case ProcessNameEnum.RestoreVoidedTicket:
                case ProcessNameEnum.ApplyTokenCharge:
                case ProcessNameEnum.AddSpecialItem:
                case ProcessNameEnum.CloseReceipt:
                case ProcessNameEnum.VoidReceipt:
                case ProcessNameEnum.CancelReceipt:
                case ProcessNameEnum.AddTipForPaymentDetail:
                case ProcessNameEnum.AddTipByTokenReceipt:
                case ProcessNameEnum.UpdateServiceChargeBySaleReceiptID:
                case ProcessNameEnum.UpdateShift:
                case ProcessNameEnum.ProcessSyncRoleForEmployee:
                case ProcessNameEnum.ReSyncItemType:
                    return true;
                default:
                    return false;
            }
        }

        private async Task StartProcess()
        {
            IDisposable auditGroup = WritesOwnAudit(CurrentProcessName) ? null
                : AuditLog.Group(AuditLog.ActionName(CurrentProcessName.ToString()), AuditSaleReceiptID(), SaleReceiptNumber);
            try
            {
                switch (CurrentProcessName)
                {
                    case ProcessNameEnum.UpdateServiceChargeBySaleReceiptID:
                        await UpdateServiceChargeBySaleReceiptID();
                        break;
                    case ProcessNameEnum.ViewShifts:
                        await ViewShifts();
                        break;
                    case ProcessNameEnum.UpdateShift:
                        await UpdateShift();
                        break;
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("StartProcess in ProcessForm", ex, new System.Collections.Generic.List<object>() { CurrentProcessName });
            }
            finally
            {
                auditGroup?.Dispose();
                CloseForm();
            }
        }

        private void CloseForm()
        {
            if (this.InvokeRequired)
            {
                this.Invoke(new System.Action(() => this.Close()));
            }
        }

        private async void BackgroundWorker_DoWork(object sender, DoWorkEventArgs e)
        {
            // Older functions: all statements of this action become one audit row. Refund items, Add special item and
            // Close ticket write their own complete row inside their transaction, so they are left out.
            bool ownAudit = WritesOwnAudit(CurrentProcessName);
            IDisposable auditGroup = ownAudit ? null : AuditLog.Group(AuditLog.ActionName(CurrentProcessName.ToString()), AuditSaleReceiptID(), SaleReceiptNumber);
            try
            {

                GetListTableInDatabaseBLogicPOS7();

                switch (CurrentProcessName)
                {
                    case ProcessNameEnum.PartialRefundItems:
                        PartialRefundItems();
                        break;
                    case ProcessNameEnum.AddSpecialItem:
                        AddSpecialItem();
                        break;
                    case ProcessNameEnum.RestoreVoidedTicket:
                        RestoreVoidedTicket();
                        break;
                    case ProcessNameEnum.ApplyTokenCharge:
                        ApplyTokenCharge();
                        break;
                    case ProcessNameEnum.CancelReceipt:
                        CancelReceipt();
                        break;
                    case ProcessNameEnum.VoidReceipt:
                        VoidReceipt();
                        break;
                    case ProcessNameEnum.GetReceiptTemplateBySaleReceiptID:
                        GetReceiptTemplateBySaleReceiptID(SaleReceiptID);
                        break;
                    case ProcessNameEnum.SaleReceipt_RefundFullAmount:
                        RefundFullAmount();
                        break;
                    case ProcessNameEnum.GetReceiptTemplateByTicketNumber:
                        GetReceiptTemplateByTicketNumber(SaleReceiptNumber);
                        break;
                    case ProcessNameEnum.AddTipByTokenReceipt:
                        UpdateTipByTokenReceipt();
                        break;
                    case ProcessNameEnum.AddTipForPaymentDetail:
                        AddTipForPaymentDetail();
                        break;
                    case ProcessNameEnum.SettleBatchOffline:
                        ProcessSettleBatchOffline();
                        break;
                    case ProcessNameEnum.SettleBatchOfflineByMerchantID:
                        SettleBatchOfflineByMerchantID(MerchantID, BatchID);
                        break;
                    case ProcessNameEnum.EmployeeView_GetEmployeeInfos:
                        GetEmployeeInfos();
                        break;
                    case ProcessNameEnum.GetRemainingBatch:
                        GetRemainingBatch();
                        break;
                    case ProcessNameEnum.ProcessSyncRoleForEmployee:
                        ProcessSyncRoleForEmployee();
                        break;
                    case ProcessNameEnum.CloseReceipt:
                        CloseReceipt();
                        break;
                    case ProcessNameEnum.HotFix_UpgradeTaxForTicket:
                        HotFix_UpgradeTaxForTicket_v3();
                        break;
                    case ProcessNameEnum.HotFix_UpdownTaxForTicket:
                        HotFix_UpdownTaxForTicket();
                        break;
                    case ProcessNameEnum.ReSyncItemType:
                        ReSyncItemType();
                        break;
                    case ProcessNameEnum.EmployeePaycor_GetEmployees:
                        EmployeePaycor_GetEmployees();
                        break;
                    case ProcessNameEnum.EmployeePaycor_GetEmployeesFromPaycor:
                        EmployeePaycor_GetEmployeesFromPaycor();
                        break;
                }
            }
            catch (Exception ex)
            {
                // log exception
                BLogicLogger.Exception("BackgroundWorker_DoWork", ex, new System.Collections.Generic.List<object>() { CurrentProcessName });
            }
            finally
            {
                auditGroup?.Dispose();
            }
        }

        private void BackgroundWorker_RunWorkerCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            try
            {
                GetReceiptTemplateByTicketNumber_Include_VOID_CLOSE_REFUND_OPER = false;

                if (!IsSuccess)
                {
                    this.Close();
                    return;
                }

                string message = string.Empty;
                switch (CurrentProcessName)
                {
                    case ProcessNameEnum.AddTipByTokenReceipt:
                        message = $"Update Tip Ticket# {SaleReceiptNumber} done. Refresh Now";
                        break;
                    default:
                        break;
                }

                if (!string.IsNullOrWhiteSpace(message))
                {
                    InformationDialogForm informationDialog = new InformationDialogForm(message);
                    informationDialog.ShowDialog();
                }

                this.Close();
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("BackgroundWorker_RunWorkerCompleted", ex, new System.Collections.Generic.List<object>() { CurrentProcessName });
            }
        }

        /// <summary>Sync employee role: TimeClock rates and PaymentRoleDetails of the date range, one execute in one transaction.</summary>
        public void ProcessSyncRoleForEmployee()
        {
            RunTicketTransaction(AuditLog.ActionName("ProcessSyncRoleForEmployee"), (sqlCommand, merchantDb) =>
            {
                int employeeID = EmployeeView_EmployeeID;
                int roleID = EmployeeView_RolesID;
                DateTime startDate = EmployeeView_StartDate;
                DateTime endDate = EmployeeView_EndDate;

                DataTable dtEmployee = Query(sqlCommand, $"Select * from Employees where EmployeeID = '{employeeID}'");
                DataTable dtRoles = Query(sqlCommand, $"Select * from Roles where RolesID = '{roleID}'");
                if (dtEmployee.Rows.Count == 0 || dtRoles.Rows.Count == 0)
                {
                    ErrorMessage = "Employee or role not found.";
                    return null;
                }

                DataRow employeeRow = dtEmployee.Rows[0];

                bool IsHourlyWage = Utility.GetBoolFromObject(employeeRow["IsHourlyWage"]);
                decimal dHourlyWage = Utility.GetDecimalFromObject(employeeRow["HourlyWage"]);
                decimal dHourlyWageOT = Utility.GetDecimalFromObject(employeeRow["HourlyWageOT"]);
                bool bIsDailyOverTime = Utility.GetBoolFromObject(employeeRow["IsDailyOverTime"]);
                bool isUsingRoleWage = Utility.GetBoolFromObject(employeeRow["IsUsingRoleWage"]);

                bool isUsingRoleTipPool = Utility.GetBoolFromObject(employeeRow["IsUsingRoleTipPool"]);
                decimal dTipRate = Utility.GetDecimalFromObject(employeeRow["TipRate"]);
                decimal dTipRateOT = Utility.GetDecimalFromObject(employeeRow["TipRateOT"]);
                decimal dTrainingTipRate = Utility.GetDecimalFromObject(employeeRow["TrainingTipRate"]);
                decimal dTrainingTipRateOT = Utility.GetDecimalFromObject(employeeRow["TrainingTipRateOT"]);
                decimal dMaxTipHour = Utility.GetDecimalFromObject(employeeRow["MaxTipHour"]);
                decimal dMaxTipHourOT = Utility.GetDecimalFromObject(employeeRow["MaxTipHourOT"]);
                decimal dHourlyWageOT2nd = Utility.GetDecimalFromObject(employeeRow["HourlyWageOT2nd"]);
                bool bIsDailyOverTime2nd = Utility.GetBoolFromObject(employeeRow["IsDailyOverTime2nd"]);

                decimal dServiceChargesRate = Utility.GetDecimalFromObject(employeeRow["ServiceChargesRate"]);
                decimal dServiceChargesRateOT = Utility.GetDecimalFromObject(employeeRow["ServiceChargesRateOT"]);
                decimal dServiceChargesMaxHour = Utility.GetDecimalFromObject(employeeRow["ServiceChargesMaxHour"]);
                decimal dServiceChargesMaxHourOT = Utility.GetDecimalFromObject(employeeRow["ServiceChargesMaxHourOT"]);
                bool dEnableTrainingMode = Utility.GetBoolFromObject(employeeRow["EnableTrainingMode"]);
                if (dEnableTrainingMode)
                {
                    dTipRate = dTrainingTipRate;
                    dTipRateOT = dTrainingTipRateOT;
                }

                if (!IsHourlyWage)
                    dHourlyWage = 0;

                DataRow drRole = dtRoles.Rows[0];
                if (isUsingRoleWage)
                {
                    IsHourlyWage = Utility.GetBoolFromObject(drRole["IsHourlyWage"]);
                    dHourlyWage = Utility.GetDecimalFromObject(drRole["HourlyWage"]);
                    dHourlyWageOT = Utility.GetDecimalFromObject(drRole["HourlyWageOT"]);
                    bIsDailyOverTime = Utility.GetBoolFromObject(drRole["IsDailyOverTime"]);
                    bIsDailyOverTime2nd = Utility.GetBoolFromObject(drRole["IsDailyOverTime2nd"]);
                    dHourlyWageOT2nd = Utility.GetDecimalFromObject(drRole["HourlyWageOT2nd"]);

                    if (!IsHourlyWage)
                        dHourlyWage = 0;
                }

                if (isUsingRoleTipPool)
                {
                    if (dEnableTrainingMode)
                    {
                        dTipRate = Utility.GetDecimalFromObject(drRole["TrainingTipRate"]);
                        dTipRateOT = Utility.GetDecimalFromObject(drRole["TrainingTipRateOT"]);
                    }
                    else
                    {
                        dTipRate = Utility.GetDecimalFromObject(drRole["TipRate"]);
                        dTipRateOT = Utility.GetDecimalFromObject(drRole["TipRateOT"]);
                    }

                    dMaxTipHour = Utility.GetDecimalFromObject(drRole["MaxTipHour"]);
                    dMaxTipHourOT = Utility.GetDecimalFromObject(drRole["MaxTipHourOT"]);

                    dServiceChargesRate = Utility.GetDecimalFromObject(drRole["ServiceChargesRate"]);
                    dServiceChargesRateOT = Utility.GetDecimalFromObject(drRole["ServiceChargesRateOT"]);
                    dServiceChargesMaxHour = Utility.GetDecimalFromObject(drRole["ServiceChargesMaxHour"]);
                    dServiceChargesMaxHourOT = Utility.GetDecimalFromObject(drRole["ServiceChargesMaxHourOT"]);
                }

                string range = $"where EmployeeID = '{employeeID}' and DateTimeIn >= '{startDate}' and DateTimeIn <= '{endDate}'";
                DataTable clocksBefore = Query(sqlCommand, $"select * from TimeClock {range}");

                // Both updates in one execute.
                var sql = $"update TimeClock set " +
                    $"HourlyWage = '{dHourlyWage}', HourlyWageOT = '{dHourlyWageOT}', HourlyWageOT2nd = '{dHourlyWageOT2nd}', " +
                    $"IsDailyOverTime = '{bIsDailyOverTime}', IsDailyOverTime2nd = '{bIsDailyOverTime2nd}', " +
                    $"TipRate = '{dTipRate}', TipRateOT = '{dTipRateOT}', " +
                    $"MaxTipHour = '{dMaxTipHour}', MaxTipHourOT = '{dMaxTipHourOT}', " +
                    $"ServiceChargesRate = '{dServiceChargesRate}', ServiceChargesRateOT = '{dServiceChargesRateOT}', " +
                    $"ServiceChargesMaxHour = '{dServiceChargesMaxHour}', ServiceChargesMaxHourOT = '{dServiceChargesMaxHourOT}', " +
                    $"RolesID = '{roleID}' " + range + ";" + Environment.NewLine +
                    $"update PaymentRoleDetails set TipRate = '{dTipRate}', TipRateOT = '{dTipRateOT}', RolesID = '{roleID}' " +
                    $"where EmployeeID = '{employeeID}' and DateCreated >= '{startDate}' and DateCreated <= '{endDate}';";
                RunQueryUpdate(sqlCommand, sql);

                Func<DataRow, string, string> col = (r, c) => r.Table.Columns.Contains(c) ? Utility.GetStringFromRow(c, r) : "";
                string name = col(employeeRow, "FirstName") + " " + col(employeeRow, "LastName");
                return new TxResult
                {
                    Summary = $"Synced role '{col(drRole, "RolesName")}' (#{roleID}) for employee {name.Trim()} (#{employeeID}), " +
                        $"{startDate:MM/dd/yyyy} - {endDate:MM/dd/yyyy}: {clocksBefore.Rows.Count} clock-in(s)",
                    Before = clocksBefore.Rows.Cast<DataRow>().Select(r => AuditLog.Pick(r, "TimeClockID", "DateTimeIn", "RolesID", "HourlyWage", "TipRate", "TipRateOT")).ToList(),
                    After = new { RolesID = roleID, HourlyWage = dHourlyWage, TipRate = dTipRate, TipRateOT = dTipRateOT },
                };
            });
        }

        private void GetEmployeeInfos()
        {
            DataTable dtEmployees = new DataTable("Employees");
            DataTable dtRoles = new DataTable("Roles");
            DataTable dtEmployeeRoles = new DataTable("EmployeeRoles");
            try
            {
                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();
                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;
                    sqlCommand.CommandText = "select EmployeeID, EmployeeCode, TRIM( EmployeeFirstName) + ' ' +  TRIM(EmployeeLastName) as EmployeeName from Employees where EmployeeID > 0 and Enable = 0";

                    SqlDataReader reader = sqlCommand.ExecuteReader();
                    dtEmployees.Load(reader);
                    reader.Close();

                    sqlCommand.CommandText = "select RolesID, RolesName from Roles where IsDeleted = '0' or IsDeleted is null";
                    reader = sqlCommand.ExecuteReader();
                    dtRoles.Load(reader);
                    reader.Close();

                    sqlCommand.CommandText = "select * from EmployeeRoles where IsDeleted = '0' or IsDeleted is null";
                    reader = sqlCommand.ExecuteReader();
                    dtEmployeeRoles.Load(reader);
                    reader.Close();

                    dtEmployees.Columns.Add("RoleName", typeof(string));
                    foreach (DataRow item in dtEmployees.Rows)
                    {
                        DataRow[] drs = dtEmployeeRoles.Select($"EmployeeID = '{Utility.GetIntFromRow("EmployeeID", item)}'", "");
                        if (drs.Length > 0)
                        {
                            List<string> roleNames = new List<string>();
                            foreach (DataRow dr in drs)
                            {
                                int roleID = Utility.GetIntFromRow("RolesID", dr);
                                DataRow[] roleRows = dtRoles.Select($"RolesID = '{roleID}'", "");
                                if (roleRows.Length > 0)
                                {
                                    roleNames.Add(Utility.GetStringFromRow("RolesName", roleRows[0]));
                                }
                            }
                            item["RoleName"] = string.Join(", ", roleNames);
                        }
                    }

                    DataSetReturn = new DataSet();
                    DataSetReturn.Tables.Add(dtEmployees);
                    DataSetReturn.Tables.Add(dtRoles);
                    DataSetReturn.Tables.Add(dtEmployeeRoles);
                }

                IsSuccess = true;
            }
            catch (Exception ex)
            {
                ErrorMessage = "Error retrieving Employees data from Blogicpos7.";
                BLogicLogger.Exception("GetEmployees", ex);
            }
        }


        private void GetReceiptTemplateByTicketNumber(string ticketNumber)
        {
            try
            {
                DataRow[] drs = null;

                SaleReceiptDTO saleReceiptDTO = new SaleReceiptDTO();
                StoreDTO storeDTO = new StoreDTO();

                DataTable dtTaxCodes = new DataTable("TaxCodes");
                DataTable dtSaleReceiptPaymentDetails = new DataTable("SaleReceiptPaymentDetails");
                DataTable dtCustomer = new DataTable("Customers");
                DataTable dtCashierID = new DataTable("CashierID");
                DataTable dtDeliveryDetails = new DataTable("DeliveryDetails");
                DataTable dtEmployeePaidID = new DataTable("EmployeePaidID");
                DataTable dtTables = new DataTable("Tables");
                DataTable dtTablesInDatabase = new DataTable("Tables");

                string TransactionStatusID = string.Empty;
                string currentCustomerName = string.Empty;
                string currentCustomerPhone = string.Empty;
                string customerID = string.Empty;
                int employeePaidID = 0;
                int cashierID = 0;
                string tableID = string.Empty;
                string saleID = null;
                string EmployeeName = "";
                string EmployeePaidName = string.Empty;
                DataTable dtConfigurations = new DataTable("Configurations");
                DataTable dtStores = new DataTable("Stores");
                SaleReceiptEntity saleReceiptEntity = null;
                using (SqlCommand sqlCommand = new SqlCommand())
                using (var conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();

                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;
                    sqlCommand.CommandText = "select * from Configurations";
                    var reader = sqlCommand.ExecuteReader();

                    dtConfigurations.Load(reader);
                    reader.Close();

                    sqlCommand.CommandText = "select * from Stores";
                    reader = sqlCommand.ExecuteReader();
                    dtStores.Load(reader);
                    reader.Close();

                    sqlCommand.CommandText = $"select * from SaleReceipts where SaleReceiptNumber like '{ticketNumber}' and TransactionStatusID = 'FIN'";
                    if (GetReceiptTemplateByTicketNumber_Include_VOID_CLOSE_REFUND_OPER)
                        sqlCommand.CommandText = $"select * from SaleReceipts where SaleReceiptNumber like '{ticketNumber}' and TransactionStatusID in ('OPER','FIN','RET','VOID')";

                    reader = sqlCommand.ExecuteReader();
                    saleReceiptDTO.SaleReceipts.Load(reader);
                    reader.Close();

                    sqlCommand.CommandText = $"SELECT TABLE_NAME " +
                        $"FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE' and TABLE_NAME in ('SaleReceiptDetailTaxDetails'," +
                        $"'SaleReceiptServiceChargeTaxDetails'," +
                        $"'DeliveryDetails', 'PaymentRoleDetails') ";
                    reader = sqlCommand.ExecuteReader();
                    dtTablesInDatabase.Load(reader);
                    reader.Close();

                    if (saleReceiptDTO.SaleReceipts?.Count == 1)
                    {

                    }
                    else if (saleReceiptDTO.SaleReceipts?.Count > 1)
                    {
                        SelectSaleReceiptForm selectSaleReceiptForm = new SelectSaleReceiptForm();

                    }
                    else
                    {
                        ErrorMessage = "Ticket not found.";
                        return;
                    }

                    saleID = Utility.GetStringFromRow("SaleReceiptID", saleReceiptDTO.SaleReceipts.Rows[0]);
                    customerID = Utility.GetStringFromRow("CustomerID", saleReceiptDTO.SaleReceipts.Rows[0]);
                    employeePaidID = Utility.GetIntFromRow("EmployeePaidID", saleReceiptDTO.SaleReceipts.Rows[0]);
                    cashierID = Utility.GetIntFromRow("CashierID", saleReceiptDTO.SaleReceipts.Rows[0]);
                    currentCustomerPhone = Utility.GetStringFromRow("CurrentCustomerPhone", saleReceiptDTO.SaleReceipts.Rows[0]);
                    currentCustomerName = Utility.GetStringFromRow("CurrentCustomerName", saleReceiptDTO.SaleReceipts.Rows[0]);
                    tableID = Utility.GetStringFromRow("TableID", saleReceiptDTO.SaleReceipts.Rows[0]);
                    TransactionStatusID = Utility.GetStringFromRow("TransactionStatusID", saleReceiptDTO.SaleReceipts.Rows[0]);

                    switch (TransactionStatusID)
                    {
                        case "OPER":
                            ErrorMessage = "Ticket is currently open. Please finish it before updating.";
                            break;
                        case "FIN":
                            break;
                        default:
                            if (GetReceiptTemplateByTicketNumber_Include_VOID_CLOSE_REFUND_OPER &&
                                (TransactionStatusID == "OPER" || TransactionStatusID == "VOID" || TransactionStatusID == "CLO" || TransactionStatusID == "RET"))
                                ErrorMessage = string.Empty;
                            else
                                ErrorMessage = "Ticket not found.";
                            break;

                    }

                    if (!string.IsNullOrWhiteSpace(ErrorMessage))
                    {
                        return;
                    }
                }

                GetReceiptTemplateBySaleReceiptID(saleID);
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Something went wrong while searching for the ticket.{Environment.NewLine}Please try again or contact TruongDS.";
                BLogicLogger.Exception("GetReceiptTemplateByTicketNumber", ex, new System.Collections.Generic.List<object>() { ticketNumber });
            }
        }

        private async Task GetReceiptTemplateBySaleReceiptID(string _saleReceiptID)
        {
            try
            {
                DataRow[] drs = null;

                SaleReceiptDTO saleReceiptDTO = new SaleReceiptDTO();
                StoreDTO storeDTO = new StoreDTO();

                DataTable dtTaxCodes = new DataTable("TaxCodes");
                DataTable dtSaleReceiptPaymentDetails = new DataTable("SaleReceiptPaymentDetails");
                DataTable dtCustomer = new DataTable("Customers");
                DataTable dtCashierID = new DataTable("CashierID");
                DataTable dtDeliveryDetails = new DataTable("DeliveryDetails");
                DataTable dtEmployeePaidID = new DataTable("EmployeePaidID");
                DataTable dtTables = new DataTable("Tables");
                DataTable dtTablesInDatabase = new DataTable("Tables");

                string TransactionStatusID = string.Empty;
                string currentCustomerName = string.Empty;
                string currentCustomerPhone = string.Empty;
                string customerID = string.Empty;
                int employeePaidID = 0;
                int cashierID = 0;
                string tableID = string.Empty;
                object saleID = null;
                string EmployeeName = "";
                string EmployeePaidName = string.Empty;
                DataTable dtConfigurations = new DataTable("Configurations");
                DataTable dtStores = new DataTable("Stores");
                SaleReceiptEntity saleReceiptEntity = null;
                using (SqlCommand sqlCommand = new SqlCommand())
                using (var conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();

                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;
                    sqlCommand.CommandText = "select * from Configurations";
                    var reader = sqlCommand.ExecuteReader();

                    dtConfigurations.Load(reader);
                    reader.Close();

                    sqlCommand.CommandText = "select * from Stores";
                    reader = sqlCommand.ExecuteReader();
                    dtStores.Load(reader);
                    reader.Close();

                    sqlCommand.CommandText = $"select * from SaleReceipts where SaleReceiptID = '{_saleReceiptID}' ";
                    if (GetReceiptTemplateByTicketNumber_Include_VOID_CLOSE_REFUND_OPER)
                        sqlCommand.CommandText = $"select * from SaleReceipts where SaleReceiptNumber = '{_saleReceiptID}' ";

                    reader = sqlCommand.ExecuteReader();
                    saleReceiptDTO.SaleReceipts.Load(reader);
                    reader.Close();

                    sqlCommand.CommandText = $"SELECT TABLE_NAME " +
                        $"FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE' and TABLE_NAME in ('SaleReceiptDetailTaxDetails'," +
                        $"'SaleReceiptServiceChargeTaxDetails'," +
                        $"'DeliveryDetails', 'PaymentRoleDetails') ";
                    reader = sqlCommand.ExecuteReader();
                    dtTablesInDatabase.Load(reader);
                    reader.Close();

                    if (saleReceiptDTO.SaleReceipts?.Count == 1)
                    {

                    }
                    else if (saleReceiptDTO.SaleReceipts?.Count > 1)
                    {
                        SelectSaleReceiptForm selectSaleReceiptForm = new SelectSaleReceiptForm();

                    }
                    else
                    {
                        ErrorMessage = "Ticket not found.";
                        return;
                    }

                    saleID = Utility.GetStringFromRow("SaleReceiptID", saleReceiptDTO.SaleReceipts.Rows[0]);
                    customerID = Utility.GetStringFromRow("CustomerID", saleReceiptDTO.SaleReceipts.Rows[0]);
                    employeePaidID = Utility.GetIntFromRow("EmployeePaidID", saleReceiptDTO.SaleReceipts.Rows[0]);
                    cashierID = Utility.GetIntFromRow("CashierID", saleReceiptDTO.SaleReceipts.Rows[0]);
                    currentCustomerPhone = Utility.GetStringFromRow("CurrentCustomerPhone", saleReceiptDTO.SaleReceipts.Rows[0]);
                    currentCustomerName = Utility.GetStringFromRow("CurrentCustomerName", saleReceiptDTO.SaleReceipts.Rows[0]);
                    tableID = Utility.GetStringFromRow("TableID", saleReceiptDTO.SaleReceipts.Rows[0]);
                    TransactionStatusID = Utility.GetStringFromRow("TransactionStatusID", saleReceiptDTO.SaleReceipts.Rows[0]);

                    if (!string.IsNullOrWhiteSpace(ErrorMessage))
                    {
                        return;
                    }

                    sqlCommand.CommandText = $"select * from SaleReceiptDetails where SaleReceiptID = '{saleID}' and Status <> '2'";
                    reader = sqlCommand.ExecuteReader();
                    saleReceiptDTO.SaleReceiptDetails.Load(reader);
                    reader.Close();

                    drs = dtTablesInDatabase.Select("TABLE_NAME = 'SaleReceiptDetailTaxDetails'", "");
                    if (drs.Length > 0)
                    {
                        sqlCommand.CommandText = $"select * from SaleReceiptDetailTaxDetails where SaleReceiptID = '{saleID}' and Status <> '2'";
                        reader = sqlCommand.ExecuteReader();
                        saleReceiptDTO.SaleReceiptDetailTaxDetails.Load(reader);
                        reader.Close();
                    }

                    drs = dtTablesInDatabase.Select("TABLE_NAME = 'SaleReceiptServiceChargeTaxDetails'", "");
                    if (drs.Length > 0)
                    {
                        sqlCommand.CommandText = $"select * from SaleReceiptServiceChargeTaxDetails where SaleReceiptID = '{saleID}'";
                        reader = sqlCommand.ExecuteReader();
                        saleReceiptDTO.SaleReceiptServiceChargeTaxDetails.Load(reader);
                        reader.Close();
                    }

                    sqlCommand.CommandText = $"select a.*,b.PaymentMethodName from SaleReceiptPaymentDetails a left join PaymentMethods b on a.PaymentMethodID = b.PaymentMethodID where SaleReceiptID = '{saleID}'";
                    reader = sqlCommand.ExecuteReader();
                    dtSaleReceiptPaymentDetails.Load(reader);
                    reader.Close();

                    drs = dtTablesInDatabase.Select("TABLE_NAME = 'DeliveryDetails'", "");
                    if (drs.Length > 0)
                    {
                        sqlCommand.CommandText = $"select ExternalDeliveryID, sum(Fee) as Fee, sum(Tip) as Tip from DeliveryDetails where SaleReceiptID = '{saleID}' group by ExternalDeliveryID";
                        reader = sqlCommand.ExecuteReader();
                        dtDeliveryDetails.Load(reader);
                        reader.Close();
                    }

                    sqlCommand.CommandText = $"select * from TaxCodes";
                    reader = sqlCommand.ExecuteReader();
                    dtTaxCodes.Load(reader);
                    reader.Close();

                    sqlCommand.CommandText = $"select * from Stores";
                    reader = sqlCommand.ExecuteReader();
                    storeDTO.Stores.Load(reader);
                    reader.Close();

                    if (!string.IsNullOrWhiteSpace(customerID))
                    {
                        sqlCommand.CommandText = $"select* from Customers where CustomerID = '{customerID}'";
                        reader = sqlCommand.ExecuteReader();
                        dtCustomer.Load(reader);
                        reader.Close();
                    }

                    if (employeePaidID > 0)
                    {
                        sqlCommand.CommandText = $"select* from Employees where EmployeeID = '{employeePaidID}'";
                        reader = sqlCommand.ExecuteReader();
                        dtEmployeePaidID.Load(reader);
                        reader.Close();
                    }

                    if (cashierID > 0 && cashierID != employeePaidID)
                    {
                        sqlCommand.CommandText = $"select* from Employees where EmployeeID = '{cashierID}'";
                        reader = sqlCommand.ExecuteReader();
                        dtCashierID.Load(reader);
                        reader.Close();
                    }

                    if (!string.IsNullOrWhiteSpace(tableID))
                    {
                        sqlCommand.CommandText = $"select* from Tables where TableID = '{tableID}'";
                        reader = sqlCommand.ExecuteReader();
                        dtTables.Load(reader);
                        reader.Close();
                    }

                }

                Utility.IsCredit = true;
                POSConfig.Configuration.ConfigValue.GetValueFromTable(dtConfigurations);
                Utility.IsUseConfigDualPrice = Utility.IsCheckUseDualPrice();
                Utility.IsCurrentPriceUseDualPrice = Utility.IsShowPriceUseDualPrice();
                Utility.IsShowCreditPriceOnScreen = POSConfig.Configuration.ConfigValue.SystemConfigValue.ShowItemPriceOnDualPriceMode == "1";
                if (!Utility.IsUseConfigDualPrice)
                    Utility.IsShowCreditPriceOnScreen = false;
                string sTaxCodeID = POSConfig.Configuration.ConfigValue.CreditCardConfigValue.TaxCodeIDForCustomFee;
                Utility.TaxPercentForSVCFee = 0;

                if (!string.IsNullOrWhiteSpace(sTaxCodeID) && !sTaxCodeID.Equals("0"))
                {
                    using (var conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                    {
                        if (conn.State == ConnectionState.Closed)
                            conn.Open();

                        string sql = $"select c.SingleTaxRatePercentage from TaxCodes a left join TaxCodeDetails b on a.TaxCodeID = b.TaxCodeID " +
                            $" left join TaxAuthorities c on b.TaxAuthorityID = c.TaxAuthorityID " +
                            $" where a.TaxCodeID = '{sTaxCodeID}'";

                        Utility.TaxPercentForSVCFee = conn.QuerySingle<decimal>(sql, null, null, 180, System.Data.CommandType.Text);
                    }
                }

                if (Utility.IsUseConfigDualPrice)
                    Utility.TaxPercentForSVCFee = 0;
                Utility.IsApplyTaxForSVCFee = !Utility.IsUseConfigDualPrice && POSConfig.Configuration.ConfigValue.CreditCardConfigValue.SVCFee > 0 && Utility.TaxPercentForSVCFee > 0;

                if (dtEmployeePaidID?.Rows.Count > 0)
                {
                    if (POSConfig.Configuration.ConfigValue.SystemConfigValue.PrintEmployeeNameOnReceipt.Equals("1")) // Only Last name
                        EmployeePaidName = Utility.GetStringFromRow("EmployeeLastName", dtEmployeePaidID.Rows[0]);
                    else if (POSConfig.Configuration.ConfigValue.SystemConfigValue.PrintEmployeeNameOnReceipt.Equals("2")) // First name, Last name
                        EmployeePaidName = Utility.GetStringFromRow("EmployeeFirstName", dtEmployeePaidID.Rows[0]) + ", " + Utility.GetStringFromRow("EmployeeLastName", dtEmployeePaidID.Rows[0]);
                    else if (POSConfig.Configuration.ConfigValue.SystemConfigValue.PrintEmployeeNameOnReceipt.Equals("3")) // Last name, First name
                        EmployeePaidName = Utility.GetStringFromRow("EmployeeLastName", dtEmployeePaidID.Rows[0]) + ", " + Utility.GetStringFromRow("EmployeeFirstName", dtEmployeePaidID.Rows[0]);
                    else
                        EmployeePaidName = Utility.GetStringFromRow("EmployeeFirstName", dtEmployeePaidID.Rows[0]);
                }

                if (dtCashierID?.Rows.Count > 0)
                {
                    if (POSConfig.Configuration.ConfigValue.SystemConfigValue.PrintEmployeeNameOnReceipt.Equals("1")) // Only Last name
                        EmployeeName = Utility.GetStringFromRow("EmployeeLastName", dtCashierID.Rows[0]);
                    else if (POSConfig.Configuration.ConfigValue.SystemConfigValue.PrintEmployeeNameOnReceipt.Equals("2")) // First name, Last name
                        EmployeeName = Utility.GetStringFromRow("EmployeeFirstName", dtCashierID.Rows[0]) + ", " + Utility.GetStringFromRow("EmployeeLastName", dtCashierID.Rows[0]);
                    else if (POSConfig.Configuration.ConfigValue.SystemConfigValue.PrintEmployeeNameOnReceipt.Equals("3")) // Last name, First name
                        EmployeeName = Utility.GetStringFromRow("EmployeeLastName", dtCashierID.Rows[0]) + ", " + Utility.GetStringFromRow("EmployeeFirstName", dtCashierID.Rows[0]);
                    else
                        EmployeeName = Utility.GetStringFromRow("EmployeeFirstName", dtCashierID.Rows[0]);
                }


                DataSet dsParentID = new DataSet();
                dsParentID.Tables.Add(new DataTable());
                dsParentID.Tables[0].Columns.Add(new DataColumn("SaleReceipt"));
                dsParentID.Tables[0].Rows.Add(new object[] { saleID });
                Utility.AddSessionFullTable(dsParentID);

                //var dsResult = Helper.ProcessRequest("SaleReceiptFacade", "SelectChildAndAssociated", dsParentID);
                //DataTable dtAssosiateTable = dsResult.Tables["AssosiateTable"];

                DataRow ReceiptRow = saleReceiptDTO.SaleReceipts.Rows[0];
                //string sPrintServer = POSConfig.Configuration.ConfigValue.SystemConfigValue.PrintServer;
                string WorkstationID = string.Empty;
                //string WorkStationCode = dtAssosiateTable.Rows[0]["WorkStationCode"].ToString();
                decimal TotalAmount = Utility.GetDecimalFromObject(dtSaleReceiptPaymentDetails.Compute("SUM(AmountTendered)", ""));
                decimal TotalCharge = Utility.GetDecimalFromObject(dtSaleReceiptPaymentDetails.Compute("SUM(AmountReturn)", ""));
                //string sCustPhone = dtAssosiateTable.Rows[0]["CustomerPhone"].ToString();
                string sCustAddress = string.Empty;
                //string sCustCompany = dtAssosiateTable.Rows[0]["CustomerCompany"].ToString();
                //string sTableName = dtAssosiateTable.Rows[0]["TableName"].ToString();
                //decimal DeliveryFee = decimal.Parse(dtAssosiateTable.Rows[0]["DeliveryFee"].ToString());
                //short SplitStatus = short.Parse(dtAssosiateTable.Rows[0]["SplitStatus"].ToString());
                //EmployeePaidName = Convert.IsDBNull(dtAssosiateTable.Rows[0]["EmployeePaidName"]) ? "" : dtAssosiateTable.Rows[0]["EmployeePaidName"].ToString();
                int ReceiptType = Utility.GetIntFromObject(ReceiptRow["SaleReceiptType"]);
                decimal ExtraFee = Utility.GetDecimalFromObject(ReceiptRow["SalesOrderFee"]);
                string sTableName = dtTables?.Rows.Count > 0 ? Utility.GetStringFromRow("TableName", dtTables.Rows[0]) : "";
                decimal DeliveryFee = Utility.GetDecimalFromObject(ReceiptRow["DeliveryFee"]);
                decimal DeliveryTip = 0;
                if (dtDeliveryDetails?.Rows.Count > 0)
                {
                    DeliveryFee = Utility.GetDecimalFromObject(dtDeliveryDetails.Rows[0]["Fee"]);
                    DeliveryTip = Utility.GetDecimalFromObject(dtDeliveryDetails.Rows[0]["Tip"]);
                }

                SaleReceipts_ReceiptInfo receiptInfoModel = Utility.ParseJsonToReceiptInfo(Utility.GetStringFromRow("ReceiptInfo", saleReceiptDTO.SaleReceipts.Rows[0]));
                if (!string.IsNullOrWhiteSpace(receiptInfoModel.LastWorkstationName))
                    WorkstationID = receiptInfoModel.LastWorkstationName;
                else
                {
                    if (!string.IsNullOrWhiteSpace(Utility.GetStringFromRow("SaleReceiptID", saleReceiptDTO.SaleReceipts.Rows[0])) &&
                    !string.IsNullOrWhiteSpace(Utility.GetStringFromRow("WorkstationName", saleReceiptDTO.SaleReceipts.Rows[0])))
                        WorkstationID = Utility.GetStringFromRow("WorkstationName", saleReceiptDTO.SaleReceipts.Rows[0]);
                }

                if (!dtTaxCodes.Columns.Contains("SortOrder"))
                    dtTaxCodes.Columns.Add("SortOrder", typeof(int));

                saleReceiptDTO.Merge(dtTaxCodes);

                ReceiptTemplate = new Templates().PrintSaleReceiptForBarResWithPrinterName(saleReceiptDTO, null, storeDTO,
                    new DataSet(), "Receipt.repx", "", EmployeeName, "POS", ReceiptType, TotalAmount,
                    TotalCharge, false, currentCustomerPhone, "", sTableName, ExtraFee, DeliveryFee, false,
                    0, dtSaleReceiptPaymentDetails, null, null, new DataTable(), EmployeePaidName, false);

                IsSuccess = true;
                SaleReceiptID = Utility.GetStringFromRow("SaleReceiptID", saleReceiptDTO.SaleReceipts.Rows[0]);
                GetReceiptTemplateByTicketNumber_TotalAmount = Utility.GetDecimalFromObject(saleReceiptDTO.SaleReceipts.Compute("SUM(TotalAmount)", "")) +
                    Utility.GetDecimalFromObject(saleReceiptDTO.SaleReceipts.Compute("SUM(SVCFeePaidAmount)", "")) -
                    Utility.GetDecimalFromObject(saleReceiptDTO.SaleReceipts.Compute("SUM(CashDiscountPaidAmount)", "")) +
                    Utility.GetDecimalFromObject(dtSaleReceiptPaymentDetails.Compute("SUM(Gratuity)", ""));
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Something went wrong while searching for the ticket.{Environment.NewLine}Please try again or contact TruongDS.";
                BLogicLogger.Exception("GetReceiptTemplateBySaleReceiptID", ex, new System.Collections.Generic.List<object>() { _saleReceiptID });
            }
        }


        /// <summary>
        /// Add tip by sale token: the token ticket is closed and its payments move to the main ticket as tip, with
        /// their PaymentRoleDetails, the main ticket FinalGratuity, the card transactions and their batches - all in
        /// one transaction (see RunTicketTransaction).
        /// </summary>
        private void UpdateTipByTokenReceipt()
        {
            RunTicketTransaction(AuditLog.ActionName("AddTipByTokenReceipt"), (sqlCommand, merchantDb) =>
            {
                DataRow[] drs = null;
                string scriptUpdate = string.Empty;

                DataTable dtSaleReceipts = Query(sqlCommand, $"select * from SaleReceipts with (UPDLOCK, ROWLOCK) where SaleReceiptID = '{SaleReceiptID}'");
                DataTable dtTokenSaleReceipts = Query(sqlCommand, $"select * from SaleReceipts with (UPDLOCK, ROWLOCK) where SaleReceiptID = '{TokenSaleReceiptID}'");
                DataTable dtTokenSaleReceiptPaymentDetails = Query(sqlCommand, $"select a.*, b.PaymentMethodType from " +
                    $" SaleReceiptPaymentDetails a with (UPDLOCK, ROWLOCK) left join PaymentMethods b on a.PaymentMethodID = b.PaymentMethodID " +
                    $" where SaleReceiptID = '{TokenSaleReceiptID}'");
                DataTable dtPaymentRoleDetails = new DataTable("PaymentRoleDetails");

                #region verify Receipt
                if (dtSaleReceipts.Rows.Count == 0)
                {
                    ErrorMessage = "The ticket does not exist.";
                    return null;
                }
                if (dtTokenSaleReceiptPaymentDetails.Rows.Count == 0)
                {
                    ErrorMessage = "The Token Receipt don't exist any Payment Detail.";
                    return null;
                }
                if (string.Equals(SaleReceiptID, TokenSaleReceiptID, StringComparison.OrdinalIgnoreCase))
                {
                    ErrorMessage = "The token ticket and the ticket are the same one.";
                    return null;
                }
                #endregion

                object tokenBefore = new
                {
                    TokenTicket = AuditLog.Pick(dtTokenSaleReceipts.Rows.Cast<DataRow>().FirstOrDefault(), "SaleReceiptNumber", "TransactionStatusID", "TotalAmount"),
                    TokenPayments = dtTokenSaleReceiptPaymentDetails.Rows.Cast<DataRow>().Select(r => AuditLog.Pick(r, "SaleReceiptPaymentDetailID", "SaleReceiptID", "AmountTendered", "Gratuity", "SVCFeeAmount", "MerchantFee", "CreditCardTransactionID")).ToList(),
                    MainTicket = AuditLog.Pick(dtSaleReceipts.Rows[0], "SaleReceiptNumber", "FinalGratuity"),
                };

                // Card transactions of the token payments, read (and locked) before anything is written.
                List<string> cardIds = dtTokenSaleReceiptPaymentDetails.Rows.Cast<DataRow>()
                    .Select(r => Utility.GetStringFromRow("CreditCardTransactionID", r)).Where(id => !string.IsNullOrWhiteSpace(id)).ToList();
                DataTable cardsBefore = cardIds.Count == 0 ? new DataTable()
                    : Query(sqlCommand, $"select * from {merchantDb}.dbo.TransactionDetail with (UPDLOCK, ROWLOCK) where ID in ({string.Join(",", cardIds.Select(id => "'" + id.Replace("'", "''") + "'"))})");

                var CashierID = Utility.GetIntFromRow("CashierID", dtSaleReceipts.Rows[0]);
                var DateCreated = Utility.GetDateTimeFromRow("DateCreated", dtSaleReceipts.Rows[0]);

                var employeeClockInInfoEntity = Helper.GetEmployeeClockInInfoEntity(sqlCommand, CashierID, DateCreated);

                scriptUpdate = $"    update SaleReceipts set TransactionStatusID = 'CLO' where SaleReceiptID = '{TokenSaleReceiptID}';";

                foreach (DataRow item in dtTokenSaleReceiptPaymentDetails.Rows)
                {
                    item["CreatedDate"] = DateCreated;
                    item["Gratuity"] = Utility.GetDecimalFromObject(item["AmountTendered"]) - Utility.GetDecimalFromObject(item["AmountReturn"]) + Utility.GetDecimalFromObject(item["Gratuity"]) + Utility.GetDecimalFromObject(item["SVCFeeAmount"]) - Utility.GetDecimalFromObject(item["CashDiscountAmount"]);

                    if (Utility.GetDecimalFromRow("SVCFeeAmount", item) != 0)
                        item["SVCFeeForGratuity"] = Math.Round(Utility.GetDecimalFromObject(item["Gratuity"]) * POSConfig.Configuration.ConfigValue.CreditCardConfigValue.SVCFee / 100, 2);
                    else
                        item["SVCFeeForGratuity"] = 0;

                    item["SVCFeeAmount"] = 0;

                    if (Utility.GetDecimalFromRow("MerchantFee", item) != 0)
                    {
                        item["MerchantFee"] = Math.Round(Utility.GetDecimalFromObject(item["Gratuity"]) * POSConfig.Configuration.ConfigValue.CreditCardConfigValue.MerchantFee / 100, 2);
                        item["MerchantFeeForTip"] = item["MerchantFee"];
                    }
                    else
                    {
                        item["MerchantFee"] = 0;
                        item["MerchantFeeForTip"] = 0;
                    }

                    scriptUpdate += $"    update SaleReceiptPaymentDetails set CreatedDate = '{DateCreated}', AmountTendered = '0', SaleReceiptID = '{SaleReceiptID}', SVCFeeAmount = '{item["SVCFeeAmount"]}', SVCFeeForGratuity = '{item["SVCFeeForGratuity"]}', Gratuity = '{item["Gratuity"]}', MerchantFee = '{item["MerchantFee"]}', MerchantFeeForTip = '{item["MerchantFeeForTip"]}' where SaleReceiptPaymentDetailID = '{item["SaleReceiptPaymentDetailID"]}';";
                }

                drs = CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'PaymentRoleDetails'", "");
                if (drs.Length > 0)
                {
                    dtPaymentRoleDetails = Query(sqlCommand, $"select top 1 * from PaymentRoleDetails where SaleReceiptID = '{SaleReceiptID}'");

                    foreach (DataRow item in dtTokenSaleReceiptPaymentDetails.Rows)
                    {
                        drs = dtPaymentRoleDetails.Select($"SaleReceiptID = '{item["SaleReceiptID"]}' and SaleReceiptPaymentDetailID = '{item["SaleReceiptPaymentDetailID"]}'", "");
                        if (drs.Length > 0)
                        {
                            scriptUpdate += $"update PaymentRoleDetails set Gratuity = '{item["Gratuity"]}', SVCFeeForGratuity = '{item["SVCFeeForGratuity"]}', MerchantFeeForTip = '{item["MerchantFeeForTip"]}' where ID = '{drs[0]["ID"]}';";
                        }
                        else
                        {
                            scriptUpdate += $"    INSERT INTO PaymentRoleDetails (ID,SaleReceiptID,SaleReceiptPaymentDetailID,PaymentMethodID,PaymentMethodType,EmployeeID,RolesID,TipRate,TipRateOT,Gratuity,SVCFeeForGratuity,MerchantFeeForTip,DateCreated,PartyServiceFeeAmount,PartyServiceFeeTaxAmount,SVCFeeForPartyServiceFeeAmount,MerchantFeeForPartyServiceFeeAmount,AutoGratuityAmount,AutoGratuityTaxAmount,SVCFeeForAutoGratuityAmount,MerchantFeeForAutoGratuityAmount,AreaFeeAmount,AreaFeeTaxAmount,SVCFeeForAreaFeeAmount,MerchantFeeForAreaFeeAmount,ServiceFee,ServiceFeeTaxAmount,SVCFeeForServiceFee,MerchantFeeForServiceFee)";
                            scriptUpdate += $"    VALUES (NEWID(), '{SaleReceiptID}', '{item["SaleReceiptPaymentDetailID"]}', '{item["PaymentMethodID"]}', '{item["PaymentMethodType"]}', '{dtSaleReceipts.Rows[0]["CashierID"]}', '{employeeClockInInfoEntity.RolesID}', '{employeeClockInInfoEntity.TipRate}', '{employeeClockInInfoEntity.TipRateOT}', '{item["Gratuity"]}', '{item["SVCFeeForGratuity"]}', '{item["MerchantFeeForTip"]}', '{DateCreated}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}'  );";
                        }
                    }
                }

                foreach (DataRow item in dtTokenSaleReceiptPaymentDetails.Rows)
                {
                    if (!string.IsNullOrWhiteSpace(Utility.GetStringFromRow("CreditCardTransactionID", item)))
                        scriptUpdate += $"update {merchantDb}.dbo.TransactionDetail with (ROWLOCK) set InvoiceNo = '{dtSaleReceipts.Rows[0]["InvoiceNum"]}', Amount = 0, Gratuity = '{item["Gratuity"]}', SubTotal= '0', TaxAmount = '0', TotalAmount = '0', TicketNumber = '{SaleReceiptNumber}', SVCFee = '0',SVCFeeForGratuity = '{item["SVCFeeForGratuity"]}',MerchantFee = '{item["MerchantFeeForTip"]}', MerchantFeeForTip = '{item["MerchantFeeForTip"]}' where ID = '{item["CreditCardTransactionID"]}';";
                }

                // Token ticket, payments, payment roles and card transactions in one execute.
                RunQueryUpdate(sqlCommand, scriptUpdate);

                // The payments moved to the main ticket; what is left on the closed token ticket leaves the reports.
                ClosedTicketRows taken = TakeOffReports(sqlCommand, TokenSaleReceiptID);
                if (taken.Payments.Count > 0)
                    throw new InvalidOperationException("A payment of the token ticket was not moved, nothing was changed.");

                UpdateFinalGratuityForSaleReceipts(sqlCommand, SaleReceiptID);

                // Every batch a moved card transaction belongs to (the old code only looked at the first one).
                foreach (string batch in cardsBefore.Rows.Cast<DataRow>().Select(r => Utility.GetStringFromRow("BatchUnique", r))
                    .Where(b => !string.IsNullOrWhiteSpace(b)).Distinct())
                    RecalculateBatch(sqlCommand, merchantDb, batch);

                DataTable paymentsAfter = Query(sqlCommand, $"select * from SaleReceiptPaymentDetails where SaleReceiptPaymentDetailID in ({string.Join(",", dtTokenSaleReceiptPaymentDetails.Rows.Cast<DataRow>().Select(r => "'" + r["SaleReceiptPaymentDetailID"] + "'"))})");
                return new TxResult
                {
                    SaleReceiptID = SaleReceiptID,
                    SaleReceiptNumber = dtSaleReceipts.Rows[0]["SaleReceiptNumber"],
                    Summary = $"Moved {dtTokenSaleReceiptPaymentDetails.Rows.Count} payment(s) of token ticket #{TokenSaleReceiptNumber} to ticket #{SaleReceiptNumber} as tip " +
                        $"({Utility.ConvertDecimalToMoneyString(dtTokenSaleReceiptPaymentDetails.Rows.Cast<DataRow>().Sum(r => Utility.GetDecimalFromRow("Gratuity", r)))}); token ticket closed",
                    Before = new { Changed = tokenBefore, ClosedTicket = taken },
                    After = new
                    {
                        TokenTicket = new { TransactionStatusID = "CLO" },
                        Payments = paymentsAfter.Rows.Cast<DataRow>().Select(r => AuditLog.Pick(r, "SaleReceiptPaymentDetailID", "SaleReceiptID", "AmountTendered", "Gratuity", "SVCFeeAmount", "SVCFeeForGratuity", "MerchantFee", "MerchantFeeForTip")).ToList(),
                    },
                };
            });
        }

        private void UpdateFinalGratuityForSaleReceipts(SqlCommand sqlCommand, string saleID)
        {
            if (ExistFinalGratuityInSaleReceipts)
            {
                var scriptUpdate = $@";WITH g AS (
                                SELECT
                                    SaleReceiptID,
                                    SUM(Gratuity) AS TotalGratuity
                                FROM SaleReceiptPaymentDetails
                                GROUP BY SaleReceiptID
                            )
                            UPDATE sr
                            SET sr.FinalGratuity = g.TotalGratuity
                            FROM SaleReceipts sr
                            JOIN g ON g.SaleReceiptID = sr.SaleReceiptID
                            WHERE sr.TransactionStatusID = 'FIN' and sr.SaleReceiptID = '{saleID}';";

                RunQueryUpdate(sqlCommand, scriptUpdate);
            }
        }

        private void RunQueryUpdate(SqlCommand sqlCommand, string scriptUpdate, SqlParameter[] cmdParams = null)
        {
            BLogicLogger.Error($"Run Script for {sqlCommand.Connection.Database} : {scriptUpdate}");
            sqlCommand.CommandText = SqlSafety.LowPriority + scriptUpdate;

            if (cmdParams != null)
            {
                for (int i = 0; i < cmdParams.Length; i++)
                {
                    SqlParameter parm = cmdParams[i];
                    sqlCommand.Parameters.Add(parm);
                }
            }

            var resultQueryUpdate = sqlCommand.ExecuteNonQuery();
            if (resultQueryUpdate < 0)
            {
                ErrorMessage = $"Something went wrong while run script update.{Environment.NewLine}Please try contact TruongDS.";
                BLogicLogger.Exception("RunQueryUpdate", null, new System.Collections.Generic.List<object>() { scriptUpdate });
                throw new Exception();
            }
            AuditLog.Statement(sqlCommand.Connection.Database, scriptUpdate, cmdParams, AuditAction(), AuditSaleReceiptID());
        }

        /// <summary>Audit "Action" for statements of this process (e.g. VoidReceipt, AddTipForPaymentDetail).</summary>
        private string AuditAction()
        {
            return CurrentProcessName == ProcessNameEnum.None ? null : CurrentProcessName.ToString();
        }

        /// <summary>Ticket this process works on, used when the statement itself does not name one.</summary>
        private string AuditSaleReceiptID()
        {
            if (!string.IsNullOrWhiteSpace(requestModel?.SaleReceiptID)) return requestModel.SaleReceiptID;
            return string.IsNullOrWhiteSpace(SaleReceiptID) ? null : SaleReceiptID;
        }

        private void UpdateBatchByBatchUnique(object batchUnique)
        {
            DataTable dtCalculateBatch = new DataTable("Batch");
            DataTable dtTransactionDetail = new DataTable("TransactionDetail");

            using (SqlCommand sqlCommand = new SqlCommand())
            using (SqlConnection conn = new SqlConnection(Helper.Merchant_Connection))
            {
                if (conn.State == ConnectionState.Closed)
                    conn.Open();

                sqlCommand.Connection = conn;
                sqlCommand.CommandType = CommandType.Text;

                var sql = $"select * from TransactionDetail where BatchUnique = '{batchUnique}'";
                sqlCommand.CommandText = sql;
                SqlDataReader reader = sqlCommand.ExecuteReader();
                dtTransactionDetail.Load(reader);
                reader.Close();

                if (dtTransactionDetail?.Rows.Count > 0)
                {
                    sql = $@"select sum(case when (TranType = 'Sale' or TranType = 'PreAuthCapture') and TranStatus = 'ACTIVE' then Total else 0 end ) -	sum(case when TranType = 'Return' then Total else 0 end ) as Total,
                       sum(case when (TranType = 'Sale' or TranType = 'PreAuthCapture') and TranStatus = 'ACTIVE' then SVCFeeForGratuity else 0 end ) as TotalSVCFeeForTip, 
                       sum(case when (TranType = 'Sale' or TranType = 'PreAuthCapture') and TranStatus = 'ACTIVE' then Amount - SVCFee else 0 end ) as TotalSales, 
                       sum(case when TranType = 'Return' then Amount - SVCFee else 0 end ) as TotalReturns, 
                       sum(case when (TranType = 'Sale' or TranType = 'PreAuthCapture') and TranStatus = 'ACTIVE' then Gratuity else 0 end ) as TotalTips, 
                       sum(case when (TranType = 'Sale' or TranType = 'PreAuthCapture') and TranStatus = 'ACTIVE' then SVCFee else 0 end ) - sum(case when TranType = 'Return' then SVCFee else 0 end ) as TotalSVCFeeAmount,
                       sum(case when (TranType = 'Sale' or TranType = 'PreAuthCapture') and TranStatus = 'ACTIVE' then Total - MerchantFee else 0 end ) -	sum(case when TranType = 'Return' then Total else 0 end ) as DepositAmount, 
                       sum(case when (TranType = 'Sale' or TranType = 'PreAuthCapture') and TranStatus = 'ACTIVE' then MerchantFee else 0 end ) as MerchantFeeAmount,
                       count(ID) as TicketCount 
                       from TransactionDetail where BatchUnique = '{batchUnique}'";

                    sqlCommand.CommandText = sql;
                    reader = sqlCommand.ExecuteReader();
                    dtCalculateBatch.Load(reader);
                    reader.Close();

                    if (dtCalculateBatch?.Rows.Count > 0)
                    {
                        sql = $"update Batch set " +
                            $" Total = '{dtCalculateBatch.Rows[0]["Total"]}'," +
                            $" TotalSVCFeeForTip = {dtCalculateBatch.Rows[0]["TotalSVCFeeForTip"]} ," +
                            $" TotalSales = {dtCalculateBatch.Rows[0]["TotalSales"]} ," +
                            $" TotalTips = '{dtCalculateBatch.Rows[0]["TotalTips"]}', " +
                            $" TotalSVCFeeAmount = {dtCalculateBatch.Rows[0]["TotalSVCFeeAmount"]}," +
                            $" DepositAmount = {dtCalculateBatch.Rows[0]["DepositAmount"]}," +
                            $" MerchantFeeAmount = {dtCalculateBatch.Rows[0]["MerchantFeeAmount"]}," +
                            $" Quantity = '{dtCalculateBatch.Rows[0]["TicketCount"]}'" +
                            $" where BatchUnique = '{batchUnique}';";

                        RunQueryUpdate(sqlCommand, sql);

                        sql = $"update TransactionDetail set " +
                            $" BatchTotal = '{dtCalculateBatch.Rows[0]["Total"]}'" +
                            $" where BatchUnique = '{batchUnique}';";

                        RunQueryUpdate(sqlCommand, sql);

                    }
                }
                else
                {
                    sql = $"delete from Batch where BatchUnique = '{batchUnique}';";

                    RunQueryUpdate(sqlCommand, sql);
                }

            }
        }

        /// <summary>
        /// Add tip to one payment: payment tip/fees, its PaymentRoleDetails row, the ticket FinalGratuity, the card
        /// transaction and its batch - all in one transaction (see RunTicketTransaction).
        /// </summary>
        private void AddTipForPaymentDetail()
        {
            RunTicketTransaction(AuditLog.ActionName("AddTipForPaymentDetail"), (sqlCommand, merchantDb) =>
            {
                DataRow[] drs = null;
                string scriptUpdate = string.Empty;
                SaleReceiptPaymentDetailEntity paymentDetailEntity = null;

                DataTable dtSaleReceipts = Query(sqlCommand, $"select * from SaleReceipts with (UPDLOCK, ROWLOCK) where SaleReceiptID = '{SaleReceiptID}'");
                DataTable dtSaleReceiptPaymentDetails = Query(sqlCommand, $"select a.*, b.PaymentMethodType from " +
                    $" SaleReceiptPaymentDetails a with (UPDLOCK, ROWLOCK) left join PaymentMethods b on a.PaymentMethodID = b.PaymentMethodID " +
                    $" where SaleReceiptPaymentDetailID = '{SaleReceiptPaymentDetailID}'");
                DataTable dtPaymentRoleDetails = new DataTable("PaymentRoleDetails");

                #region verify Receipt
                if (dtSaleReceipts.Rows.Count == 0 || dtSaleReceiptPaymentDetails.Rows.Count == 0)
                {
                    ErrorMessage = "The Receipt don't exist any Payment Detail.";
                    return null;
                }

                DataRow paymentBefore = dtSaleReceiptPaymentDetails.Rows[0];
                paymentDetailEntity = SaleReceiptPaymentDetailEntity.FromDataRow(paymentBefore);

                paymentDetailEntity.Gratuity = AddTipForPaymentDetail_Gratuity;

                if (paymentDetailEntity.SVCFeeAmount != 0)
                    paymentDetailEntity.SVCFeeForGratuity = Math.Round(paymentDetailEntity.Gratuity * POSConfig.Configuration.ConfigValue.CreditCardConfigValue.SVCFee / 100, 2);
                else
                    paymentDetailEntity.SVCFeeForGratuity = 0;

                if (paymentDetailEntity.MerchantFee != 0)
                {
                    paymentDetailEntity.MerchantFee = Math.Round((paymentDetailEntity.AmountTendered - paymentDetailEntity.AmountReturn + paymentDetailEntity.Gratuity) * POSConfig.Configuration.ConfigValue.CreditCardConfigValue.MerchantFee / 100, 2);
                    paymentDetailEntity.MerchantFeeForTip = Math.Round(paymentDetailEntity.Gratuity * POSConfig.Configuration.ConfigValue.CreditCardConfigValue.MerchantFee / 100, 2);
                }
                else
                {
                    paymentDetailEntity.MerchantFee = 0;
                    paymentDetailEntity.MerchantFeeForTip = 0;
                }
                #endregion

                // Card transaction, read (and locked) before anything is written.
                DataRow saleBefore = null;
                if (!string.IsNullOrWhiteSpace(paymentDetailEntity.CreditCardTransactionID))
                {
                    DataTable sale = Query(sqlCommand, $"select * from {merchantDb}.dbo.TransactionDetail with (UPDLOCK, ROWLOCK) where ID = '{paymentDetailEntity.CreditCardTransactionID}'");
                    saleBefore = sale.Rows.Count > 0 ? sale.Rows[0] : null;
                }

                var CashierID = Utility.GetIntFromRow("CashierID", dtSaleReceipts.Rows[0]);
                var DateCreated = Utility.GetDateTimeFromRow("DateCreated", dtSaleReceipts.Rows[0]);

                var employeeClockInInfoEntity = Helper.GetEmployeeClockInInfoEntity(sqlCommand, CashierID, DateCreated);

                scriptUpdate = $"    update SaleReceiptPaymentDetails set Gratuity = '{paymentDetailEntity.Gratuity}', " +
                    $" SVCFeeForGratuity = '{paymentDetailEntity.SVCFeeForGratuity}', " +
                    $" MerchantFee = '{paymentDetailEntity.MerchantFee}', " +
                    $" MerchantFeeForTip = '{paymentDetailEntity.MerchantFeeForTip}' " +
                    $" where SaleReceiptPaymentDetailID = '{paymentDetailEntity.SaleReceiptPaymentDetailID}';";

                drs = CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'PaymentRoleDetails'", "");
                if (drs.Length > 0)
                {
                    dtPaymentRoleDetails = Query(sqlCommand, $"select top 1 * from PaymentRoleDetails where SaleReceiptID = '{SaleReceiptID}' and SaleReceiptPaymentDetailID = '{SaleReceiptPaymentDetailID}'");

                    drs = dtPaymentRoleDetails.Select($"SaleReceiptID = '{paymentDetailEntity.SaleReceiptID}' and SaleReceiptPaymentDetailID = '{paymentDetailEntity.SaleReceiptPaymentDetailID}'", "");
                    if (drs.Length > 0)
                    {
                        scriptUpdate += $"update PaymentRoleDetails set Gratuity = '{paymentDetailEntity.Gratuity}', SVCFeeForGratuity = '{paymentDetailEntity.SVCFeeForGratuity}', MerchantFeeForTip = '{paymentDetailEntity.MerchantFeeForTip}' where ID = '{drs[0]["ID"]}';";
                    }
                    else
                    {
                        scriptUpdate += $"    INSERT INTO PaymentRoleDetails (ID,SaleReceiptID,SaleReceiptPaymentDetailID,PaymentMethodID,PaymentMethodType,EmployeeID,RolesID,TipRate,TipRateOT,Gratuity,SVCFeeForGratuity,MerchantFeeForTip,DateCreated,PartyServiceFeeAmount,PartyServiceFeeTaxAmount,SVCFeeForPartyServiceFeeAmount,MerchantFeeForPartyServiceFeeAmount,AutoGratuityAmount,AutoGratuityTaxAmount,SVCFeeForAutoGratuityAmount,MerchantFeeForAutoGratuityAmount,AreaFeeAmount,AreaFeeTaxAmount,SVCFeeForAreaFeeAmount,MerchantFeeForAreaFeeAmount,ServiceFee,ServiceFeeTaxAmount,SVCFeeForServiceFee,MerchantFeeForServiceFee)";
                        scriptUpdate += $"    VALUES (NEWID(), '{paymentDetailEntity.SaleReceiptID}', '{paymentDetailEntity.SaleReceiptPaymentDetailID}', '{paymentDetailEntity.PaymentMethodID}', '{paymentDetailEntity.PaymentMethodType}', '{dtSaleReceipts.Rows[0]["CashierID"]}', '{employeeClockInInfoEntity.RolesID}', '{employeeClockInInfoEntity.TipRate}', '{employeeClockInInfoEntity.TipRateOT}', '{paymentDetailEntity.Gratuity}', '{paymentDetailEntity.SVCFeeForGratuity}', '{paymentDetailEntity.MerchantFeeForTip}', '{DateCreated}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}', '{0}'  );";
                    }
                }

                if (saleBefore != null)
                {
                    scriptUpdate += $"update {merchantDb}.dbo.TransactionDetail with (ROWLOCK) set Gratuity = '{paymentDetailEntity.Gratuity}'," +
                        $" SVCFeeForGratuity = '{paymentDetailEntity.SVCFeeForGratuity}'," +
                        $" MerchantFee = '{paymentDetailEntity.MerchantFee}'," +
                        $" Total = Amount + {paymentDetailEntity.Gratuity}," +
                        $" MerchantFeeForTip = '{paymentDetailEntity.MerchantFeeForTip}' " +
                        $" where ID = '{paymentDetailEntity.CreditCardTransactionID}';";
                }

                // Payment, payment role and card transaction in one execute.
                RunQueryUpdate(sqlCommand, scriptUpdate);

                UpdateFinalGratuityForSaleReceipts(sqlCommand, SaleReceiptID);

                string batchUnique = saleBefore == null ? "" : Utility.GetStringFromRow("BatchUnique", saleBefore);
                if (!string.IsNullOrWhiteSpace(batchUnique))
                    RecalculateBatch(sqlCommand, merchantDb, batchUnique);

                DataRow paymentAfter = Query(sqlCommand, $"select * from SaleReceiptPaymentDetails where SaleReceiptPaymentDetailID = '{SaleReceiptPaymentDetailID}'").Rows[0];
                DataRow saleAfter = saleBefore == null ? null
                    : Query(sqlCommand, $"select * from {merchantDb}.dbo.TransactionDetail where ID = '{paymentDetailEntity.CreditCardTransactionID}'").Rows.Cast<DataRow>().FirstOrDefault();
                string[] paymentColumns = { "SaleReceiptPaymentDetailID", "AmountTendered", "Gratuity", "SVCFeeForGratuity", "MerchantFee", "MerchantFeeForTip" };
                string[] saleColumns = { "ID", "Number", "Amount", "Gratuity", "Total", "SVCFeeForGratuity", "MerchantFee", "MerchantFeeForTip", "BatchUnique", "BatchTotal" };

                return new TxResult
                {
                    SaleReceiptID = SaleReceiptID,
                    SaleReceiptNumber = dtSaleReceipts.Rows[0]["SaleReceiptNumber"],
                    Summary = $"Tip {Utility.ConvertDecimalToMoneyString(Utility.GetDecimalFromRow("Gratuity", paymentBefore))} -> {Utility.ConvertDecimalToMoneyString(paymentDetailEntity.Gratuity)} " +
                        $"on payment {SaleReceiptPaymentDetailID}" + (saleBefore != null ? $", card transaction {Utility.GetStringFromRow("Number", saleBefore)}" : ""),
                    Before = new { Payment = AuditLog.Pick(paymentBefore, paymentColumns), CardTransaction = AuditLog.Pick(saleBefore, saleColumns) },
                    After = new { Payment = AuditLog.Pick(paymentAfter, paymentColumns), CardTransaction = AuditLog.Pick(saleAfter, saleColumns) },
                };
            });
        }

        private void ProcessSettleBatchOffline()
        {

            try
            {
                DataTable dtTransactionDetail = new DataTable("TransactionDetail");
                DataTable dtGroupSettleBatch = new DataTable("TransactionDetail");

                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.Merchant_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();

                    string sql = $"select distinct MerchantID, BatchID from TransactionDetail where ISNULL(BatchUnique,'') = '' and WorkstationID <> '00000000-0000-0000-0000-000000000000';";

                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;
                    sqlCommand.CommandText = sql;
                    SqlDataReader reader = sqlCommand.ExecuteReader();
                    dtGroupSettleBatch.Load(reader);
                    reader.Close();
                }

                foreach (DataRow item in dtGroupSettleBatch.Rows)
                {
                    SettleBatchOfflineByMerchantID(item["MerchantID"], item["BatchID"]);
                }

                IsSuccess = true;
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("ProcessSettleBatchOffline", ex);
            }
        }

        private void SettleBatchOfflineByMerchantID(object merchantID, object batchID)
        {

            try
            {
                CSetting.Init();

                DataTable dtTransactionDetail = new DataTable("TransactionDetail");
                DataTable dtGroupSettleBatch = new DataTable("TransactionDetail");

                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.Merchant_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();

                    string sql = $"select distinct MerchantID, BatchID from TransactionDetail where ISNULL(BatchUnique,'') = '' and MerchantID = '{merchantID}' and BatchID = '{batchID}' ;";

                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;
                    sqlCommand.CommandText = sql;
                    SqlDataReader reader = sqlCommand.ExecuteReader();
                    dtGroupSettleBatch.Load(reader);
                    reader.Close();
                }

                foreach (DataRow item in dtGroupSettleBatch.Rows)
                {
                    dtTransactionDetail.Rows.Clear();
                    using (SqlCommand sqlCommand = new SqlCommand())
                    using (SqlConnection conn = new SqlConnection(Helper.Merchant_Connection))
                    {
                        if (conn.State == ConnectionState.Closed)
                            conn.Open();

                        string sql = $"select * from TransactionDetail where MerchantID = '{item["MerchantID"]}' and BatchID = '{item["BatchID"]}' and ISNULL(BatchUnique,'') = '';";

                        sqlCommand.Connection = conn;
                        sqlCommand.CommandType = CommandType.Text;
                        sqlCommand.CommandText = sql;
                        SqlDataReader reader = sqlCommand.ExecuteReader();
                        dtTransactionDetail.Load(reader);
                        reader.Close();
                    }

                    object[] objResult = this.AddBatch(dtTransactionDetail);

                    bool sIsResult = false;
                    string sBatchUnique = string.Empty;
                    decimal sTotalMerchantFee = 0;
                    string stransID = string.Empty;
                    decimal sRemainingMerchantFee = 0;
                    bool sIsReCaculateMerchantFee = false;
                    if (objResult.Length >= 6)
                    {
                        sIsResult = Convert.ToBoolean(objResult[0]);
                        sBatchUnique = objResult[1].ToString();
                        sTotalMerchantFee = Convert.ToDecimal(objResult[2]);
                        stransID = objResult[3].ToString();
                        sRemainingMerchantFee = Convert.ToDecimal(objResult[4]);
                        sIsReCaculateMerchantFee = Convert.ToBoolean(objResult[5]);
                    }

                    ProcessBatchCloseLocal(batch.BatchID, batch.Total, batch.BatchUnique, batch.MerchantID);

                    ReCalculateMerchantFeeTransactionDetailByBatch(sBatchUnique, sIsReCaculateMerchantFee, sTotalMerchantFee, stransID, sRemainingMerchantFee);
                }

                IsSuccess = true;
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("ProcessSettleBatchOffline", ex);
            }
        }

        public object[] AddBatch(DataTable dtTransactionDetail) //public bool AddBatch()
        {
            batch = new BatchStatus();
            string sBatchUnique = string.Empty;
            string stransID = string.Empty;
            decimal sRemainingMerchantFee = 0;
            bool sIsReCaculateMerchantFee = false;
            decimal dTotalMerchantFee = 0;
            try
            {
                int iCount = 0;
                decimal dTotal = 0;
                decimal dEBT_FoodAmount = 0;
                decimal dSVCFeeAmount = 0;
                decimal dSVCFeeForTip = 0;
                decimal dTotalSales = 0;
                decimal dTotalTips = 0;
                decimal dTotalReturns = 0;
                string sWorkstationName = string.Empty;
                //int iOrderID = 0;

                decimal dSVCFeeAmountForRefund = 0;
                //decimal sCalMerchantFeeForTip = 0;
                List<decimal> lstMerchantFeePercent = new List<decimal>();
                List<string> lstSVCFeeType = new List<string>();
                decimal tempTotalMerchantFeeAmount_Current = 0;

                if (dtTransactionDetail?.Rows.Count > 0)
                {
                    foreach (DataRow dr in dtTransactionDetail.Rows)
                    {
                        string result = dr["Result"].ToString();
                        string type = dr["TranType"].ToString();
                        string sMerchantID = dr["MerchantID"].ToString();
                        decimal subTotal = Utility.GetDecimalFromRow("Total", dr);
                        decimal subAmount = Utility.GetDecimalFromRow("Amount", dr);
                        decimal subSVCFeeAmount = Utility.GetDecimalFromRow("SVCFee", dr);
                        decimal subSVCFeeForTip = Utility.GetDecimalFromRow("SVCFeeForGratuity", dr);
                        decimal subReturn = Utility.GetDecimalFromRow("Amount", dr);
                        decimal subTip = Utility.GetDecimalFromRow("Gratuity", dr);
                        string tranStatus = dr["TranStatus"].ToString();
                        decimal subMerchantFee = Utility.GetDecimalFromRow("MerchantFee", dr);

                        string dSVCFeeType = dr["SVCFeeType"].ToString();
                        decimal dMerchantFeePercent = Utility.GetDecimalFromRow("MerchantFeePercent", dr);

                        //if (dr["OrderID"] != null && !string.IsNullOrEmpty(dr["OrderID"].ToString()))
                        //{
                        //    int.TryParse(dr["OrderID"].ToString(), out iOrderID);
                        //}
                        // && iOrderID < 9001 && iOrderID < 9999

                        if (result == "Approved")
                        {
                            if (!lstMerchantFeePercent.Contains(dMerchantFeePercent))
                                lstMerchantFeePercent.Add(dMerchantFeePercent);
                            if (!lstSVCFeeType.Contains(dSVCFeeType))
                                lstSVCFeeType.Add(dSVCFeeType);

                            if (string.IsNullOrEmpty(batch.BatchID))
                            {
                                batch.BatchID = dr["BatchID"].ToString();
                                batch.MerchantID = dr["MerchantID"].ToString();
                            }
                            iCount++;
                            if (!string.IsNullOrEmpty(dr["WorkstationName"].ToString()))
                                sWorkstationName = dr["WorkstationName"].ToString();

                            if (type == "Sale" || type == "PreAuthCapture")
                            {
                                if (tranStatus == "ACTIVE")
                                {
                                    dTotal += subTotal;
                                    dTotalSales += (subAmount - subSVCFeeAmount);
                                    dTotalTips += subTip;
                                    dSVCFeeAmount += subSVCFeeAmount;
                                    dSVCFeeForTip += subSVCFeeForTip;
                                    dTotalMerchantFee += subMerchantFee;

                                    tempTotalMerchantFeeAmount_Current += POSConfig.Configuration.ConfigValue.CreditCardConfigValue.MerchantFee;
                                    //sCalMerchantFeeForTip += CHelper.CalculateMerchantFeeForTip(subTip);
                                    if (dr["TenderType"].ToString() == "EBT_Food")
                                    {
                                        dEBT_FoodAmount += subAmount;
                                    }
                                }

                            }
                            else if (type == "Return")
                            {
                                dSVCFeeAmountForRefund += subSVCFeeAmount;
                                dTotal -= subTotal;
                                dTotalReturns += subReturn;
                                dSVCFeeAmount -= subSVCFeeAmount;
                            }
                        }
                    }

                    batch.TotalReturns = dTotalReturns - dSVCFeeAmountForRefund;
                    batch.TotalSales = dTotalSales;
                    batch.TotalTips = dTotalTips;
                    batch.WorkStationName = sWorkstationName;
                    batch.TransactionCount = iCount;
                    batch.Total = dTotal;
                    batch.MerchantFeePercent = POSConfig.Configuration.ConfigValue.CreditCardConfigValue.MerchantFee;
                    //batch.MerchantFeeAmount = CHelper.CalculateMerchantFee(dTotal + dTotalReturns);
                    if (POSConfig.Configuration.ConfigValue.CreditCardConfigValue.SVCFeeType == 1)
                        batch.MerchantFeeAmount = CHelper.CalculateMerchantFee(dTotal + dTotalReturns); //- dEBT_FoodAmount // edit by tuanph.2023.03.30
                    else
                    {
                        dTotalMerchantFee = tempTotalMerchantFeeAmount_Current;
                        batch.MerchantFeeAmount = dTotalMerchantFee;
                    }

                    batch.DepositAmount = dTotal - batch.MerchantFeeAmount;
                    batch.TotalSVCFeeAmount = dSVCFeeAmount;
                    batch.TotalSVCFeeForTip = dSVCFeeForTip;


                    sRemainingMerchantFee = batch.MerchantFeeAmount - dTotalMerchantFee;
                    if (sRemainingMerchantFee != 0)
                    {
                        DataRow[] drsID = dtTransactionDetail.Select(" (TranType='Sale' OR TranType='PreAuthCapture') AND TranStatus='ACTIVE' AND MerchantFee >= " + Math.Abs(sRemainingMerchantFee) + "", "Date DESC");
                        if (drsID.Length > 0)
                            stransID = Convert.ToString(drsID[0]["ID"]);
                    }
                }
                if (iCount == 0)
                {
                    return new object[] { true, string.Empty, 0, string.Empty, 0, false }; //return true;
                }

                DateTime minDate = Utility.GetDateTimeFromObject(dtTransactionDetail.Compute("MAX(Date)", ""));

                batch.Status = "Closed";
                batch.BatchUnique = Guid.NewGuid().ToString();

                DataSet dsResult = new DataSet();
                DataSet dsParams = new DataSet();
                DataTable dtbatch = CModel.Convert.BatchToDataTable(batch, batch.MerchantID);
                dtbatch.Rows[0]["Date"] = minDate;

                dsParams.Tables.Add(dtbatch);
                BusinessServiceClientModel.Helper.Parameters.SetService(BusinessServiceClientModel.Helper.ServiceNames.DATABASE_SERVICE, dsParams);
                BusinessServiceClientModel.Helper.Parameters.SetAction(BusinessServiceClientModel.Helper.Actions.ADD_BATCH_ACTION, dsParams);
                dsResult = CFacade.DoAction(dsParams);

                sIsReCaculateMerchantFee = false;
                if (lstMerchantFeePercent != null)
                {
                    if (lstMerchantFeePercent.Count > 1)
                        sIsReCaculateMerchantFee = true;
                    else if (lstMerchantFeePercent.Count == 1)
                        sIsReCaculateMerchantFee = lstMerchantFeePercent[0] != POSConfig.Configuration.ConfigValue.CreditCardConfigValue.MerchantFee;
                }
                if (lstSVCFeeType != null && !sIsReCaculateMerchantFee)
                {
                    if (lstSVCFeeType.Count > 1)
                        sIsReCaculateMerchantFee = true;
                    else if (lstSVCFeeType.Count == 1)
                        sIsReCaculateMerchantFee = Convert.ToString(lstSVCFeeType[0]) != POSConfig.Configuration.ConfigValue.CreditCardConfigValue.SVCFeeType.ToString();
                }
                sBatchUnique = batch.BatchUnique;

            }
            catch (Exception ex)
            {
                return new object[] { false, string.Empty, 0, string.Empty, 0, false };
            }
            return new object[] { true, sBatchUnique, dTotalMerchantFee, stransID, sRemainingMerchantFee, sIsReCaculateMerchantFee };
        }

        public void ProcessBatchCloseLocal(object BatchID, object BatchTotal, object BatchUnique, object MerchantID)
        {
            try
            {
                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.Merchant_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();

                    string sql = $"UPDATE dbo.transactiondetail WITH (ROWLOCK) " +
                        $"	SET " +
                        $"		BatchStatus = 'Closed'," +
                        $"		BatchTotal='{BatchTotal}'," +
                        $"		BatchUnique='{BatchUnique}'" +
                        $"	WHERE MerchantID = '{MerchantID}' and BatchID = '{BatchID}' and ISNULL(BatchUnique,'') = ''" +
                        $"	AND TenderType!='GiftCard'";

                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;
                    sqlCommand.CommandText = SqlSafety.LowPriority + sql;
                    var result = sqlCommand.ExecuteNonQuery();

                    if (result <= 0)
                    {
                        BLogicLogger.Error($"ProcessBatchCloseLocal error with:  {sql}");
                    }
                    else
                    {
                        AuditLog.Statement(conn.Database, sql, null, "ProcessBatchCloseLocal");
                    }
                }
            }
            catch (Exception ex)
            {
                // log exception
                BLogicLogger.Exception("ProcessBatchCloseLocal", ex);
            }
        }

        public void ReCalculateMerchantFeeTransactionDetailByBatch(string sBatchUnique, bool IsReCaculateMerchantFee, decimal dTotalMerchantFee, string stransID, decimal dRemainingMerchantFee)
        {
            if (!string.IsNullOrEmpty(sBatchUnique) && POSConfig.Configuration.ConfigValue.CreditCardConfigValue.MerchantFee == 0 && dTotalMerchantFee != 0)
            {
                UpdateMerchantFeeAmountByMerchantFeePercent(sBatchUnique, 0, 0, POSConfig.Configuration.ConfigValue.CreditCardConfigValue.SVCFeeType.ToString());
            }
            else
            {
                if (!string.IsNullOrEmpty(sBatchUnique) && ((POSConfig.Configuration.ConfigValue.CreditCardConfigValue.MerchantFee != 0 && dTotalMerchantFee == 0) || IsReCaculateMerchantFee))
                    UpdateMerchantFeeAmountByMerchantFeePercent(sBatchUnique, POSConfig.Configuration.ConfigValue.CreditCardConfigValue.MerchantFee, POSConfig.Configuration.ConfigValue.CreditCardConfigValue.BaseAmountFee, POSConfig.Configuration.ConfigValue.CreditCardConfigValue.SVCFeeType.ToString());
                else
                    if (!string.IsNullOrEmpty(stransID))
                    UpdateMerchantFeeAmountByTransID(stransID, dRemainingMerchantFee);
            }
        }

        public DataSet UpdateMerchantFeeAmountByMerchantFeePercent(string dBatchUnique, decimal dCurrentMerchantFeePercent, decimal dBaseAmountFee, string dSVCFeeType)
        {
            DataSet dsResult = new DataSet();
            DataSet dsParams = new DataSet();
            DataTable dt = new DataTable("TransactionDetail");
            dt.Columns.Add("BatchUnique", typeof(string));
            dt.Columns.Add("MerchantFeePercent", typeof(decimal));
            dt.Columns.Add("BaseAmountFee", typeof(decimal));
            dt.Columns.Add("SVCFeeType", typeof(string));
            dt.Rows.Add(dBatchUnique, dCurrentMerchantFeePercent, dBaseAmountFee, dSVCFeeType);
            dsParams.Tables.Add(dt);
            BusinessServiceClientModel.Helper.Parameters.SetService(BusinessServiceClientModel.Helper.ServiceNames.DATABASE_SERVICE, dsParams);
            BusinessServiceClientModel.Helper.Parameters.SetAction(BusinessServiceClientModel.Helper.Actions.RE_CALCULATE_MERCHANT_FEE_FOR_TRANSACTIONS_BY_BATCH, dsParams);
            dsResult = CFacade.DoAction(dsParams);
            return dsResult;
        }

        public DataSet UpdateMerchantFeeAmountByTransID(string dTransID, decimal dMerchantFee)
        {
            DataSet dsResult = new DataSet();
            DataSet dsParams = new DataSet();
            DataTable dt = new DataTable("TransactionDetail");
            dt.Columns.Add("ID", typeof(string));
            dt.Columns.Add("MerchantFee", typeof(decimal));
            dt.Rows.Add(dTransID, dMerchantFee);
            dsParams.Tables.Add(dt);
            BusinessServiceClientModel.Helper.Parameters.SetService(BusinessServiceClientModel.Helper.ServiceNames.DATABASE_SERVICE, dsParams);
            BusinessServiceClientModel.Helper.Parameters.SetAction(BusinessServiceClientModel.Helper.Actions.UPDATE_MERCHANT_FEE_FOR_TRANSACTIONDETAIL_BY_TRANS_ID, dsParams);
            dsResult = CFacade.DoAction(dsParams);
            return dsResult;
        }

        public void GetRemainingBatch()
        {
            try
            {
                IsSuccess = false;
                DataTable dtGroupSettleBatch = new DataTable("TransactionDetail");
                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.Merchant_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();

                    string sql = $@";WITH F AS (
                                        SELECT MerchantID, BatchID,WorkstationName, TerminalIpAddress, ID
                                        FROM TransactionDetail
                                        WHERE ISNULL(BatchUnique, '') = ''
                                          AND WorkstationID <> '00000000-0000-0000-0000-000000000000'
                                    ),
                                    Batches AS (
                                        SELECT
                                            MerchantID,
                                            STRING_AGG(CONVERT(varchar(50), BatchID), ', ') AS BatchIDs
                                        FROM (
                                            SELECT DISTINCT MerchantID, BatchID
                                            FROM F
                                        ) d
                                        GROUP BY MerchantID
                                    ),
                                    Agg AS (
                                        SELECT
                                            MerchantID,
                                            MAX(TerminalIpAddress) AS TerminalIpAddress,
                                            COUNT(ID) AS CountTicket,
                                            MAX(WorkstationName) AS WorkstationName
                                        FROM F
                                        GROUP BY MerchantID
                                    )
                                    SELECT
                                        a.MerchantID,
                                        b.BatchIDs AS BatchID,
                                        a.TerminalIpAddress,
                                        a.CountTicket,
                                        a.WorkstationName 
                                    FROM Agg a
                                    JOIN Batches b ON b.MerchantID = a.MerchantID
                                    ORDER BY a.MerchantID;
                                    ";

                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;
                    sqlCommand.CommandText = sql;
                    SqlDataReader reader = sqlCommand.ExecuteReader();
                    dtGroupSettleBatch.Load(reader);
                    reader.Close();
                }

                DataTableReturn = dtGroupSettleBatch;

                IsSuccess = true;

            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("GetRemainingBatch in SettleBatchOfflineForm", ex);
            }
        }

        /// <summary>
        /// Close ticket: status CLO, its PaymentRoleDetails removed, its card transactions taken out of their batch
        /// (BatchStatus Closed, BatchUnique empty) and those batches recalculated. One transaction on one connection
        /// (Merchant reached by name): all of it is saved or none of it, with one audit row.
        /// A closed ticket must not be counted or shown on any report, see TakeOffReports: its payments are only kept in the audit row.
        /// </summary>
        public void CloseReceipt()
        {
            try
            {
                SqlSafety.RunWithRetry(CloseReceiptOnce);
                IsSuccess = true;
            }
            catch (Exception ex) when (SqlSafety.IsBusy(ex))
            {
                ErrorMessage = SqlSafety.BusyMessage;
                BLogicLogger.Exception("CloseReceipt gave up after retries", ex);
            }
            catch (Exception ex)
            {
                ErrorMessage = ex.Message;
                BLogicLogger.Exception("CloseReceipt in ProcessForm", ex);
            }
            finally
            {
                AuditLog.EndCapture();
            }
        }

        /// <summary>Only OPEN, FINISHED, REFUND, VOIDED and CANCELED (CANR) tickets may become CLO. Every other status stays as it is.</summary>
        public static bool CanCloseStatus(string status)
        {
            return status == "OPER" || status == "FIN" || status == "RET" || status == "VOID" || status == "CANR";
        }

        public static string CloseRefusedMessage(object ticketNumber, string status)
        {
            string name = status == "CLO" ? "already CLOSED" : (string.IsNullOrWhiteSpace(status) ? "unknown" : status);
            return $"Ticket #{ticketNumber} is {name}. Only OPEN, FINISHED, REFUND, VOIDED or CANCELED tickets can be closed - nothing was changed.";
        }

        /// <summary>Item status the POS gives the items of a VOID ticket: no report lists them.</summary>
        internal const int VoidedItemStatus = 3;

        /// <summary>Rows <see cref="TakeOffReports"/> removed or changed, as they were: part of the audit row of the operation.</summary>
        private class ClosedTicketRows
        {
            public List<Dictionary<string, object>> Payments = new List<Dictionary<string, object>>();
            public List<Dictionary<string, object>> Items = new List<Dictionary<string, object>>();
            public List<Dictionary<string, object>> PaymentRoleDetails = new List<Dictionary<string, object>>();
        }

        /// <summary>
        /// Takes tickets that were just set to CLO off every report. Many POS/web reports only leave out VOID and REVOI and
        /// read the money from SaleReceiptPaymentDetails, and the canceled items lists take every item of a CLO ticket. So
        /// the payments (and payment roles) still on the tickets are removed and the items set to status 3 (as on a VOID
        /// ticket). Runs inside the caller's transaction; the caller must put the returned rows in its audit row: they are
        /// the only copy left, to look up or restore them.
        /// </summary>
        private static ClosedTicketRows TakeOffReports(SqlCommand cmd, params string[] closedTicketIDs)
        {
            if (!AuditLog.Enabled)
                throw new InvalidOperationException("The tool's log table is not available, so the payments of the closed ticket cannot be kept - nothing was changed.");

            bool hasPaymentRoles = Rows(cmd, "select object_id('PaymentRoleDetails')").Rows[0][0] != DBNull.Value;
            ClosedTicketRows taken = new ClosedTicketRows();
            foreach (string id in closedTicketIDs)
            {
                taken.Payments.AddRange(AllColumns(LoadRows(cmd, "select * from SaleReceiptPaymentDetails with (UPDLOCK, ROWLOCK) where SaleReceiptID = @id", id)));
                taken.Items.AddRange(AllColumns(LoadRows(cmd, "select SaleReceiptID, SaleReceiptDetailID, Status from SaleReceiptDetails with (UPDLOCK, ROWLOCK) where SaleReceiptID = @id", id)));
                if (hasPaymentRoles)
                    taken.PaymentRoleDetails.AddRange(AllColumns(LoadRows(cmd, "select * from PaymentRoleDetails with (UPDLOCK, ROWLOCK) where SaleReceiptID = @id", id)));

                ExecuteLogged(cmd, (hasPaymentRoles ? "delete from PaymentRoleDetails where SaleReceiptID = @id;" + Environment.NewLine : "") +
                    $"update SaleReceiptDetails set Status = {VoidedItemStatus} where SaleReceiptID = @id and ISNULL(Status, -1) <> {VoidedItemStatus};" + Environment.NewLine +
                    "delete from SaleReceiptPaymentDetails where SaleReceiptID = @id;", new SqlParameter("@id", id));
            }
            return taken;
        }

        /// <summary>Every column of every row, for an audit row the data may have to be restored from.</summary>
        private static List<Dictionary<string, object>> AllColumns(DataTable table)
        {
            string[] columns = table.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToArray();
            return table.Rows.Cast<DataRow>().Select(r => AuditLog.Pick(r, columns)).ToList();
        }

        private void CloseReceiptOnce()
        {
            string merchantDb = "[" + Helper.Merchant_Name.Replace("]", "]]") + "]";
            string cardIds = "select CreditCardTransactionID from SaleReceiptPaymentDetails where SaleReceiptID = @id and ISNULL(CreditCardTransactionID, '') <> ''";

            using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
            {
                conn.Open();
                SqlSafety.PrepareTransactionalSession(conn);
                using (SqlTransaction transaction = conn.BeginTransaction())
                using (SqlCommand cmd = conn.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    AuditLog.BeginCapture();

                    DataTable receipt = LoadRows(cmd, "select * from SaleReceipts with (UPDLOCK, ROWLOCK) where SaleReceiptID = @id", SaleReceiptID);
                    if (receipt.Rows.Count == 0)
                        throw new Exception("Ticket not found.");
                    // Read under the lock, so a ticket voided or canceled on the POS after it was searched is refused too.
                    string statusNow = Utility.GetStringFromRow("TransactionStatusID", receipt.Rows[0]);
                    if (!CanCloseStatus(statusNow))
                        throw new InvalidOperationException(CloseRefusedMessage(receipt.Rows[0]["SaleReceiptNumber"], statusNow));
                    // A VOID ticket also has a VoidSale row for each card Sale (a new Number, same RefNo + InvoiceNo + AuthCode,
                    // whether the POS or this tool made it). Close those too, or they still show as open transactions.
                    string cardRows = $"ID in ({cardIds})";
                    if (statusNow == "VOID")
                        cardRows = $"({cardRows} or ID in (select v.ID from {merchantDb}.dbo.TransactionDetail v" +
                            $" join {merchantDb}.dbo.TransactionDetail s on s.RefNo = v.RefNo and s.InvoiceNo = v.InvoiceNo and s.AuthCode = v.AuthCode" +
                            $" where v.TranType = 'VoidSale' and s.TranType = 'Sale' and ISNULL(s.RefNo, '') <> '' and s.ID in ({cardIds})))";
                    DataTable cardsBefore = LoadRows(cmd, $"select ID, Number, TranType, TranStatus, BatchStatus, BatchUnique, Total from {merchantDb}.dbo.TransactionDetail with (UPDLOCK, ROWLOCK) where {cardRows}", SaleReceiptID);
                    List<string> batches = cardsBefore.Rows.Cast<DataRow>().Select(r => Utility.GetStringFromRow("BatchUnique", r))
                        .Where(b => !string.IsNullOrWhiteSpace(b) && b != Guid.Empty.ToString()).Distinct().ToList();

                    // The card rows first: they are found through the payments, which TakeOffReports removes.
                    string sql = "update SaleReceipts set TransactionStatusID = 'CLO' where SaleReceiptID = @id;" + Environment.NewLine +
                        $"update {merchantDb}.dbo.TransactionDetail with (ROWLOCK) set BatchStatus = 'Closed', BatchUnique = @empty where {cardRows};";
                    ExecuteLogged(cmd, sql, new SqlParameter("@id", SaleReceiptID), new SqlParameter("@empty", Guid.Empty.ToString()));
                    ClosedTicketRows taken = TakeOffReports(cmd, SaleReceiptID);

                    foreach (string batch in batches)
                        RecalculateBatch(cmd, merchantDb, batch);

                    // By ID: the payments that led to the card rows are gone now.
                    string closedIds = string.Join(",", cardsBefore.Rows.Cast<DataRow>().Select(r => "'" + Utility.GetStringFromRow("ID", r).Replace("'", "''") + "'").DefaultIfEmpty("''"));
                    DataTable cardsAfter = LoadRows(cmd, $"select ID, Number, TranType, TranStatus, BatchStatus, BatchUnique, Total from {merchantDb}.dbo.TransactionDetail where ID in ({closedIds})", SaleReceiptID);
                    DataRow ticket = receipt.Rows[0];
                    object before = new
                    {
                        Ticket = AuditLog.Pick(ticket, "SaleReceiptNumber", "TransactionStatusID", "TotalAmount", "PaidAmount"),
                        taken.Payments,
                        taken.Items,
                        taken.PaymentRoleDetails,
                        CardTransactions = cardsBefore.Rows.Cast<DataRow>().Select(r => AuditLog.Pick(r, "ID", "Number", "TranType", "BatchStatus", "BatchUnique", "Total")).ToList(),
                    };
                    object after = new
                    {
                        Ticket = new { TransactionStatusID = "CLO" },
                        Payments = 0,
                        ItemStatus = VoidedItemStatus,
                        PaymentRoleDetails = 0,
                        CardTransactions = cardsAfter.Rows.Cast<DataRow>().Select(r => AuditLog.Pick(r, "ID", "Number", "TranType", "BatchStatus", "BatchUnique", "Total")).ToList(),
                        RecalculatedBatches = batches,
                    };
                    string summary = $"Closed ticket #{ticket["SaleReceiptNumber"]} (was {ticket["TransactionStatusID"]})" +
                        (taken.Payments.Count > 0 ? $", moved {taken.Payments.Count} payment(s) to this log" : "") +
                        (taken.PaymentRoleDetails.Count > 0 ? $", removed {taken.PaymentRoleDetails.Count} payment role row(s)" : "") +
                        (cardsBefore.Rows.Count > 0 ? $", took {cardsBefore.Rows.Count} card transaction(s) out of {batches.Count} batch(es)" : "");
                    AuditLog.Write(cmd, AuditLog.ActionName("CloseReceipt"), SaleReceiptID, ticket["SaleReceiptNumber"], summary, before, after, AuditLog.EndCapture());

                    transaction.Commit();
                }
            }
        }


        public void HotFix_UpgradeTaxForTicket()
        {
            try
            {
                string sql = string.Empty;
                decimal oldTax = 7.75m;
                decimal newTax = 10.5m;
                DateTime startDate = new DateTime(2025, 10, 23, 0, 0, 0);
                DateTime endDate = new DateTime(2025, 10, 24, 23, 59, 59);
                DataRow[] drs = null;
                DataTable dtSaleReceiptUpdates = new DataTable("SaleReceipts");

                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();
                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;

                    drs = CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'SaleReceiptDetailTaxDetails'", "");
                    if (drs.Length > 0)
                    {
                        sql = $"select a.SaleReceiptID" +
                       $" from SaleReceipts a left join SaleReceiptDetailTaxDetails b on a.SaleReceiptID = b.SaleReceiptID " +
                       $" where b.TaxRate = {oldTax} and a.TransactionStatusID in ('FIN','CANR','VOID') " +
                       $" group by a.SaleReceiptID";
                    }
                    else
                    {
                        sql = $"select a.SaleReceiptID" +
                       $" from SaleReceipts a left join SaleReceiptDetails b on a.SaleReceiptID = b.SaleReceiptID " +
                       $" where b.TaxRate = {oldTax} and a.TransactionStatusID in ('FIN','CANR','VOID') " +
                       $" group by a.SaleReceiptID";
                    }

                    sqlCommand.CommandText = sql;
                    var reader = sqlCommand.ExecuteReader();
                    dtSaleReceiptUpdates.Load(reader);

                    reader.Close();
                }

                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    foreach (DataRow item in dtSaleReceiptUpdates.Rows)
                    {
                        DataTable dtSaleReceipts = new DataTable("SaleReceipts");
                        DataTable dtOLDSaleReceiptDetails = new DataTable("SaleReceiptDetails");
                        DataTable dtOLDSaleReceiptDetailTaxDetails = new DataTable("SaleReceiptDetailTaxDetails");
                        DataTable dtSaleReceiptDetails = new DataTable("SaleReceiptDetails");
                        DataTable dtSaleReceiptDetailTaxDetails = new DataTable("SaleReceiptDetailTaxDetails");

                        if (conn.State == ConnectionState.Closed)
                            conn.Open();
                        sqlCommand.Connection = conn;
                        sqlCommand.CommandType = CommandType.Text;

                        sql = $"select * " +
                            $" from SaleReceipts " +
                            $" where SaleReceiptID = '{item["SaleReceiptID"]}' ";

                        sqlCommand.CommandText = sql;
                        var reader = sqlCommand.ExecuteReader();
                        dtSaleReceipts.Load(reader);
                        reader.Close();

                        sql = $"select * " +
                            $" from SaleReceiptDetails " +
                            $" where SaleReceiptID = '{item["SaleReceiptID"]}' ";

                        sqlCommand.CommandText = sql;
                        reader = sqlCommand.ExecuteReader();
                        dtOLDSaleReceiptDetails.Load(reader);
                        reader.Close();

                        if (Utility.GetDecimalFromRow("TaxAmount", dtSaleReceipts.Rows[0]) == 0)
                        {
                            sql = $"update SaleReceiptDetails set TaxRate = '{newTax}' where TaxRate = '{oldTax}' and SaleReceiptID = '{item["SaleReceiptID"]}';";
                            RunQueryUpdate(sqlCommand, sql);

                            drs = CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'SaleReceiptDetailTaxDetails'", "");
                            if (drs.Length > 0)
                            {
                                sql = $"update SaleReceiptDetailTaxDetails set TaxRate = '{newTax}' where TaxRate = '{oldTax}' and SaleReceiptID = '{item["SaleReceiptID"]}';";
                                RunQueryUpdate(sqlCommand, sql);
                            }
                            continue;
                        }

                        sql = $"update SaleReceiptDetails set TaxRate = '{newTax}', TaxAmount = ROUND(CAST(ExtendedPrice AS decimal(19,4)) * {newTax} / 100, 2) where TaxRate = '{oldTax}' and SaleReceiptID = '{item["SaleReceiptID"]}';";
                        RunQueryUpdate(sqlCommand, sql);

                        sql = $"select * " +
                                $" from SaleReceiptDetails " +
                                $" where SaleReceiptID = '{item["SaleReceiptID"]}' and TaxAmount <> 0 and (Status = 0 or Status = 98) and IsCompItem = 0";

                        sqlCommand.CommandText = sql;
                        reader = sqlCommand.ExecuteReader();
                        dtSaleReceiptDetails.Load(reader);
                        reader.Close();

                        drs = CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'SaleReceiptDetailTaxDetails'", "");
                        if (drs.Length > 0)
                        {
                            sql = $"select * " +
                                $" from SaleReceiptDetailTaxDetails " +
                                $" where SaleReceiptID = '{item["SaleReceiptID"]}' ";

                            sqlCommand.CommandText = sql;
                            reader = sqlCommand.ExecuteReader();
                            dtOLDSaleReceiptDetailTaxDetails.Load(reader);
                            reader.Close();

                            sql = $"update SaleReceiptDetailTaxDetails set TaxRate = '{newTax}', TaxAmount = ROUND(CAST(ExtendedPrice AS decimal(19,4)) * {newTax} / 100, 2) where TaxRate = '{oldTax}' and SaleReceiptID = '{item["SaleReceiptID"]}';";
                            RunQueryUpdate(sqlCommand, sql);

                            sql = $"select * " +
                                $" from SaleReceiptDetailTaxDetails " +
                                $" where SaleReceiptID = '{item["SaleReceiptID"]}' and TaxAmount <> 0 and (Status = 0 or Status = 98) and IsCompItem = 0";

                            sqlCommand.CommandText = sql;
                            reader = sqlCommand.ExecuteReader();
                            dtSaleReceiptDetailTaxDetails.Load(reader);
                            reader.Close();

                            if (dtSaleReceiptDetailTaxDetails?.Rows.Count > 0)
                            {
                                decimal subTotal = Utility.GetDecimalFromObject(dtSaleReceiptDetailTaxDetails.Compute("SUM(ExtendedPrice)", ""));
                                decimal oldTotalTax = Utility.GetDecimalFromObject(dtSaleReceiptDetailTaxDetails.Compute("SUM(TaxAmount)", ""));
                                decimal newTotalTax = Math.Round(subTotal * newTax / 100, 2);

                                var balance = newTotalTax - oldTotalTax;
                                if (balance != 0)
                                {
                                    foreach (DataRow row in dtSaleReceiptDetailTaxDetails.Rows)
                                    {
                                        decimal taxAmount = Utility.GetDecimalFromObject(row["TaxAmount"]);
                                        if (taxAmount > balance)
                                        {
                                            row["TaxAmount"] = taxAmount + balance;

                                            sql = $"Update SaleReceiptDetailTaxDetails set TaxAmount = '{row["TaxAmount"]}' where SaleReceiptDetailTaxDetailID = '{row["SaleReceiptDetailTaxDetailID"]}';";

                                            RunQueryUpdate(sqlCommand, sql);

                                            break;

                                        }
                                    }
                                }

                                sql = string.Empty;
                                foreach (DataRow row in dtOLDSaleReceiptDetails.Rows)
                                {
                                    decimal oldItemTax = Utility.GetDecimalFromObject(row["TaxAmount"]);
                                    decimal oldExtendedPrice = Utility.GetDecimalFromObject(row["ExtendedPrice"]);
                                    decimal newItemTax = Utility.GetDecimalFromObject(dtSaleReceiptDetailTaxDetails.Compute("SUM(TaxAmount)", $"SaleReceiptDetailID = '{row["SaleReceiptDetailID"]}'"));

                                    balance = Math.Abs(oldItemTax - newItemTax);
                                    if (balance != 0)
                                    {
                                        row["ExtendedPrice"] = Utility.GetDecimalFromObject(row["ExtendedPrice"]) - balance;
                                        row["TaxAmount"] = newItemTax;
                                        row["DiscountCode"] = 1;
                                        row["ItemDiscountValue"] = Utility.GetDecimalFromObject(row["ItemDiscountValue"]) + balance;
                                        row["ItemDiscountType"] = 2;
                                        row["ItemdiscountRate"] = Math.Round(balance / (Utility.GetDecimalFromObject(row["Quantity"]) * Utility.GetDecimalFromObject(row["Price"])) * 100, 13);

                                        sql += $"Update SaleReceiptDetails set " +
                                            $" ExtendedPrice = {row["ExtendedPrice"]}, " +
                                            $" TaxAmount = '{row["TaxAmount"]}', " +
                                            $" DiscountCode = '{row["DiscountCode"]}', " +
                                            $" ItemDiscountType = '{row["ItemDiscountType"]}', " +
                                            $" ReasonCodeDiscountItem = '-105', " +
                                            $" ItemDiscountValue = '{row["ItemDiscountValue"]}', " +
                                            $" ItemdiscountRate = '{row["ItemdiscountRate"]}' " +
                                            $" where SaleReceiptDetailID = '{row["SaleReceiptDetailID"]}';";

                                        sql += $"Update SaleReceiptDetailTaxDetails set ExtendedPrice = {row["ExtendedPrice"]} where SaleReceiptDetailID = '{row["SaleReceiptDetailID"]}';";
                                    }

                                }
                                RunQueryUpdate(sqlCommand, sql);

                                var newDiscount = Utility.GetDecimalFromObject(dtOLDSaleReceiptDetails.Compute("SUM(ItemDiscountValue)", ""));
                                var oldDiscount = Utility.GetDecimalFromObject(dtSaleReceipts.Rows[0]["TotalDiscountAmount"]);
                                sql = $"update SaleReceipts set TaxAmount = '{newTotalTax}', ReturnCode = '-105', GlobalDiscountAmount = '{oldDiscount + newDiscount}', TotalDiscountAmount = '{oldDiscount + newDiscount}' where SaleReceiptID = '{dtSaleReceipts.Rows[0]["SaleReceiptID"]}';";
                                RunQueryUpdate(sqlCommand, sql);
                            }
                        }
                        else
                        {
                            if (dtSaleReceiptDetails?.Rows.Count > 0)
                            {
                                decimal subTotal = Utility.GetDecimalFromObject(dtSaleReceiptDetails.Compute("SUM(ExtendedPrice)", ""));
                                decimal oldTotalTax = Utility.GetDecimalFromObject(dtSaleReceiptDetails.Compute("SUM(TaxAmount)", ""));
                                decimal newTotalTax = Math.Round(subTotal * newTax / 100, 2);

                                var balance = newTotalTax - oldTotalTax;
                                if (balance != 0)
                                {
                                    foreach (DataRow row in dtSaleReceiptDetails.Rows)
                                    {
                                        decimal taxAmount = Utility.GetDecimalFromObject(row["TaxAmount"]);
                                        if (taxAmount > balance)
                                        {
                                            row["TaxAmount"] = taxAmount + balance;

                                            sql = $"Update SaleReceiptDetails set TaxAmount = '{row["TaxAmount"]}' where SaleReceiptDetailID = '{row["SaleReceiptDetailID"]}';";

                                            RunQueryUpdate(sqlCommand, sql);

                                            break;

                                        }
                                    }
                                }

                                sql = string.Empty;
                                foreach (DataRow row in dtOLDSaleReceiptDetails.Rows)
                                {
                                    decimal oldItemTax = Utility.GetDecimalFromObject(row["TaxAmount"]);
                                    decimal oldExtendedPrice = Utility.GetDecimalFromObject(row["ExtendedPrice"]);
                                    decimal newItemTax = Utility.GetDecimalFromObject(dtSaleReceiptDetails.Compute("SUM(TaxAmount)", $"SaleReceiptDetailID = '{row["SaleReceiptDetailID"]}'"));

                                    balance = Math.Abs(oldItemTax - newItemTax);
                                    if (balance != 0)
                                    {
                                        row["ExtendedPrice"] = Utility.GetDecimalFromObject(row["ExtendedPrice"]) - balance;
                                        row["TaxAmount"] = newItemTax;
                                        row["DiscountCode"] = 1;
                                        row["ItemDiscountValue"] = Utility.GetDecimalFromObject(row["ItemDiscountValue"]) + balance;
                                        row["ItemDiscountType"] = 2;
                                        row["ItemdiscountRate"] = Math.Round(balance / (Utility.GetDecimalFromObject(row["Quantity"]) * Utility.GetDecimalFromObject(row["Price"])) * 100, 13);

                                        sql += $"Update SaleReceiptDetails set " +
                                            $" ExtendedPrice = {row["ExtendedPrice"]}, " +
                                            $" TaxAmount = '{row["TaxAmount"]}', " +
                                            $" DiscountCode = '{row["DiscountCode"]}', " +
                                            $" ItemDiscountType = '{row["ItemDiscountType"]}', " +
                                            $" ReasonCodeDiscountItem = '-105', " +
                                            $" ItemDiscountValue = '{row["ItemDiscountValue"]}', " +
                                            $" ItemdiscountRate = '{row["ItemdiscountRate"]}' " +
                                            $" where SaleReceiptDetailID = '{row["SaleReceiptDetailID"]}';";
                                    }

                                }
                                RunQueryUpdate(sqlCommand, sql);

                                var newDiscount = Utility.GetDecimalFromObject(dtOLDSaleReceiptDetails.Compute("SUM(ItemDiscountValue)", ""));
                                var oldDiscount = Utility.GetDecimalFromObject(dtSaleReceipts.Rows[0]["TotalDiscountAmount"]);
                                sql = $"update SaleReceipts set TaxAmount = '{newTotalTax}', ReturnCode = '-105', GlobalDiscountAmount = '{oldDiscount + newDiscount}', TotalDiscountAmount = '{oldDiscount + newDiscount}' where SaleReceiptID = '{dtSaleReceipts.Rows[0]["SaleReceiptID"]}';";
                                RunQueryUpdate(sqlCommand, sql);
                            }
                        }
                    }

                    IsSuccess = true;
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("HotFix_UpgradeTaxForTicket in ProcessForm", ex);
            }
        }

        public void HotFix_UpgradeTaxForTicket_v2()
        {
            try
            {
                string sql = string.Empty;
                decimal oldTax = 7.75m;
                decimal newTax = 10.5m;
                DateTime startDate = new DateTime(2025, 10, 23, 0, 0, 0);
                DateTime endDate = new DateTime(2025, 10, 24, 23, 59, 59);
                DataRow[] drs = null;
                DataTable dtSaleReceiptUpdates = new DataTable("SaleReceipts");

                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();
                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;

                    drs = CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'SaleReceiptDetailTaxDetails'", "");
                    if (drs.Length > 0)
                    {
                        sql = $"select a.SaleReceiptID" +
                       $" from SaleReceipts a left join SaleReceiptDetailTaxDetails b on a.SaleReceiptID = b.SaleReceiptID " +
                       $" where b.TaxRate = {oldTax} and a.TransactionStatusID in ('FIN','CANR','VOID') " +
                       $" group by a.SaleReceiptID";
                    }
                    else
                    {
                        sql = $"select a.SaleReceiptID" +
                       $" from SaleReceipts a left join SaleReceiptDetails b on a.SaleReceiptID = b.SaleReceiptID " +
                       $" where b.TaxRate = {oldTax} and a.TransactionStatusID in ('FIN','CANR','VOID') " +
                       $" group by a.SaleReceiptID";
                    }

                    sqlCommand.CommandText = sql;
                    var reader = sqlCommand.ExecuteReader();
                    dtSaleReceiptUpdates.Load(reader);

                    reader.Close();
                }

                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    foreach (DataRow item in dtSaleReceiptUpdates.Rows)
                    {
                        DataTable dtSaleReceipts = new DataTable("SaleReceipts");
                        DataTable dtOLDSaleReceiptDetails = new DataTable("SaleReceiptDetails");
                        DataTable dtOLDSaleReceiptDetailTaxDetails = new DataTable("SaleReceiptDetailTaxDetails");
                        DataTable dtSaleReceiptDetails = new DataTable("SaleReceiptDetails");
                        DataTable dtSaleReceiptDetailTaxDetails = new DataTable("SaleReceiptDetailTaxDetails");

                        if (conn.State == ConnectionState.Closed)
                            conn.Open();
                        sqlCommand.Connection = conn;
                        sqlCommand.CommandType = CommandType.Text;

                        sql = $"select * " +
                            $" from SaleReceipts " +
                            $" where SaleReceiptID = '{item["SaleReceiptID"]}' ";

                        sqlCommand.CommandText = sql;
                        var reader = sqlCommand.ExecuteReader();
                        dtSaleReceipts.Load(reader);
                        reader.Close();

                        sql = $"select * " +
                            $" from SaleReceiptDetails " +
                            $" where SaleReceiptID = '{item["SaleReceiptID"]}' ";

                        sqlCommand.CommandText = sql;
                        reader = sqlCommand.ExecuteReader();
                        dtOLDSaleReceiptDetails.Load(reader);
                        reader.Close();

                        sql = $"select * " +
                                $" from SaleReceiptDetailTaxDetails " +
                                $" where SaleReceiptID = '{item["SaleReceiptID"]}' ";

                        sqlCommand.CommandText = sql;
                        reader = sqlCommand.ExecuteReader();
                        dtOLDSaleReceiptDetailTaxDetails.Load(reader);
                        reader.Close();

                        if (Utility.GetDecimalFromRow("TaxAmount", dtSaleReceipts.Rows[0]) == 0)
                        {
                            sql = $"update SaleReceiptDetails set TaxRate = '{newTax}' where TaxRate = '{oldTax}' and SaleReceiptID = '{item["SaleReceiptID"]}';";
                            RunQueryUpdate(sqlCommand, sql);

                            drs = CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'SaleReceiptDetailTaxDetails'", "");
                            if (drs.Length > 0)
                            {
                                sql = $"update SaleReceiptDetailTaxDetails set TaxRate = '{newTax}' where TaxRate = '{oldTax}' and SaleReceiptID = '{item["SaleReceiptID"]}';";
                                RunQueryUpdate(sqlCommand, sql);
                            }
                            continue;
                        }

                        drs = CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'SaleReceiptDetailTaxDetails'", "");
                        if (drs.Length > 0)
                        {
                            sql = string.Empty;
                            foreach (DataRow row in dtOLDSaleReceiptDetailTaxDetails.Rows)
                            {
                                decimal extendedPrice = Utility.GetDecimalFromObject(row["ExtendedPrice"]);
                                decimal taxAmount = Utility.GetDecimalFromObject(row["TaxAmount"]);
                                decimal newExtendedPrice = Math.Round((extendedPrice + taxAmount) / 1.105m, 2);
                                decimal newTaxAmount = (extendedPrice + taxAmount) - newExtendedPrice;
                                decimal taxRate = Utility.GetDecimalFromObject(row["TaxRate"]);
                                decimal quantity = Utility.GetDecimalFromObject(row["Quantity"]);
                                decimal price = Utility.GetDecimalFromObject(row["Price"]);
                                decimal newPrice = price - ((newTaxAmount - taxAmount) / quantity);

                                if (taxRate == newTax)
                                    continue;

                                if (taxAmount == 0)
                                {
                                    sql += $"update SaleReceiptDetailTaxDetails set TaxRate = '{newTax}' where SaleReceiptDetailTaxDetailID = '{row["SaleReceiptDetailTaxDetailID"]}'";
                                    continue;
                                }

                                row["ExtendedPrice"] = newExtendedPrice;
                                row["TaxAmount"] = newTaxAmount;

                                sql += $"update SaleReceiptDetailTaxDetails set Price = '{newPrice}', ExtendedPrice = '{newExtendedPrice}', TaxAmount = '{newTaxAmount}', TaxRate = '{newTax}' where SaleReceiptDetailTaxDetailID = '{row["SaleReceiptDetailTaxDetailID"]}'";
                            }
                            RunQueryUpdate(sqlCommand, sql);

                            sql = string.Empty;
                            foreach (DataRow row in dtOLDSaleReceiptDetails.Rows)
                            {

                                decimal extendedPrice = Utility.GetDecimalFromObject(row["ExtendedPrice"]);
                                decimal taxAmount = Utility.GetDecimalFromObject(row["TaxAmount"]);
                                decimal newTaxAmount = Utility.GetDecimalFromObject(dtOLDSaleReceiptDetailTaxDetails.Compute("SUM(TaxAmount)", $"SaleReceiptDetailID = '{row["SaleReceiptDetailID"]}'"));
                                decimal newExtendedPrice = (extendedPrice + taxAmount) - newTaxAmount;
                                decimal quantity = Utility.GetDecimalFromObject(row["Quantity"]);
                                decimal price = Utility.GetDecimalFromObject(row["Price"]);
                                decimal newPrice = price - ((newTaxAmount - taxAmount) / quantity);

                                if (taxAmount == 0)
                                {
                                    sql += $"update SaleReceiptDetails set TaxRate = '{newTax}' where SaleReceiptDetailID = '{row["SaleReceiptDetailID"]}'";
                                    continue;
                                }

                                row["ExtendedPrice"] = newExtendedPrice;
                                row["TaxAmount"] = newTaxAmount;

                                sql += $"update SaleReceiptDetails set Price = '{newPrice}', RegularPrice = '{newPrice}', DualPrice = '{newPrice}', PriceCash = '{newPrice}', PriceCC = '{newPrice}', ExtendedPrice = '{newExtendedPrice}', TaxAmount = '{newTaxAmount}', TaxRate = '{newTax}' where SaleReceiptDetailID = '{row["SaleReceiptDetailID"]}'";
                            }
                            RunQueryUpdate(sqlCommand, sql);

                            object newTotalTax = dtOLDSaleReceiptDetailTaxDetails.Compute("SUM(TaxAmount)", "");
                            sql = $"update SaleReceipts set TaxAmount = '{newTotalTax}' where SaleReceiptID = '{item["SaleReceiptID"]}';";
                            RunQueryUpdate(sqlCommand, sql);
                        }
                        else
                        {
                            IsSuccess = false;
                            return;
                        }
                    }

                    IsSuccess = true;
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("HotFix_UpgradeTaxForTicket in ProcessForm", ex);
            }
        }

        public void HotFix_UpgradeTaxForTicket_v3()
        {
            try
            {
                string sql = string.Empty;
                decimal oldTax = 7.75m;
                decimal newTax = 10.5m;
                DateTime startDate = new DateTime(2025, 10, 23, 0, 0, 0);
                DateTime endDate = new DateTime(2025, 10, 24, 23, 59, 59);
                DataRow[] drs = null;
                DataTable dtSaleReceiptUpdates = new DataTable("SaleReceipts");

                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();
                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;

                    drs = CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'SaleReceiptDetailTaxDetails'", "");
                    if (drs.Length > 0)
                    {
                        sql = $"select a.SaleReceiptID" +
                       $" from SaleReceipts a left join SaleReceiptDetailTaxDetails b on a.SaleReceiptID = b.SaleReceiptID " +
                       $" where b.TaxRate = {oldTax} and a.TransactionStatusID in ('FIN','CANR','VOID') " +
                       $" group by a.SaleReceiptID";
                    }
                    else
                    {
                        sql = $"select a.SaleReceiptID" +
                       $" from SaleReceipts a left join SaleReceiptDetails b on a.SaleReceiptID = b.SaleReceiptID " +
                       $" where b.TaxRate = {oldTax} and a.TransactionStatusID in ('FIN','CANR','VOID') " +
                       $" group by a.SaleReceiptID";
                    }

                    sqlCommand.CommandText = sql;
                    var reader = sqlCommand.ExecuteReader();
                    dtSaleReceiptUpdates.Load(reader);

                    reader.Close();
                }

                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    foreach (DataRow item in dtSaleReceiptUpdates.Rows)
                    {
                        DataTable dtSaleReceipts = new DataTable("SaleReceipts");
                        DataTable dtOLDSaleReceiptDetails = new DataTable("SaleReceiptDetails");
                        DataTable dtOLDSaleReceiptDetailTaxDetails = new DataTable("SaleReceiptDetailTaxDetails");
                        DataTable dtSaleReceiptDetails = new DataTable("SaleReceiptDetails");
                        DataTable dtSaleReceiptDetailTaxDetails = new DataTable("SaleReceiptDetailTaxDetails");

                        if (conn.State == ConnectionState.Closed)
                            conn.Open();
                        sqlCommand.Connection = conn;
                        sqlCommand.CommandType = CommandType.Text;

                        sql = $"select * " +
                            $" from SaleReceipts " +
                            $" where SaleReceiptID = '{item["SaleReceiptID"]}' ";

                        sqlCommand.CommandText = sql;
                        var reader = sqlCommand.ExecuteReader();
                        dtSaleReceipts.Load(reader);
                        reader.Close();

                        sql = $"select * " +
                            $" from SaleReceiptDetails " +
                            $" where SaleReceiptID = '{item["SaleReceiptID"]}' ";

                        sqlCommand.CommandText = sql;
                        reader = sqlCommand.ExecuteReader();
                        dtOLDSaleReceiptDetails.Load(reader);
                        reader.Close();

                        sql = $"select * " +
                                $" from SaleReceiptDetailTaxDetails " +
                                $" where SaleReceiptID = '{item["SaleReceiptID"]}' ";

                        sqlCommand.CommandText = sql;
                        reader = sqlCommand.ExecuteReader();
                        dtOLDSaleReceiptDetailTaxDetails.Load(reader);
                        reader.Close();

                        if (Utility.GetDecimalFromRow("TaxAmount", dtSaleReceipts.Rows[0]) == 0)
                        {
                            sql = $"update SaleReceiptDetails set TaxRate = '{newTax}' where TaxRate = '{oldTax}' and SaleReceiptID = '{item["SaleReceiptID"]}';";
                            RunQueryUpdate(sqlCommand, sql);

                            drs = CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'SaleReceiptDetailTaxDetails'", "");
                            if (drs.Length > 0)
                            {
                                sql = $"update SaleReceiptDetailTaxDetails set TaxRate = '{newTax}' where TaxRate = '{oldTax}' and SaleReceiptID = '{item["SaleReceiptID"]}';";
                                RunQueryUpdate(sqlCommand, sql);
                            }
                            continue;
                        }

                        sql = $"update SaleReceiptDetailTaxDetails set TaxRate = '{newTax}', TaxAmount = ROUND(CAST(ExtendedPrice AS decimal(19,4)) * {newTax} / 100, 2) where TaxRate = '{oldTax}' and SaleReceiptID = '{item["SaleReceiptID"]}';";
                        RunQueryUpdate(sqlCommand, sql);

                        sql = $"select * " +
                                $" from SaleReceiptDetailTaxDetails " +
                                $" where SaleReceiptID = '{item["SaleReceiptID"]}' ";

                        sqlCommand.CommandText = sql;
                        reader = sqlCommand.ExecuteReader();
                        dtSaleReceiptDetailTaxDetails.Load(reader);
                        reader.Close();

                        decimal subTotal = Utility.GetDecimalFromObject(dtSaleReceiptDetailTaxDetails.Compute("SUM(ExtendedPrice)", ""));
                        decimal oldTotalTax = Utility.GetDecimalFromObject(dtSaleReceiptDetailTaxDetails.Compute("SUM(TaxAmount)", ""));
                        decimal newTotalTax = Math.Round(subTotal * newTax / 100, 2);

                        var balance = newTotalTax - oldTotalTax;
                        if (balance != 0)
                        {
                            foreach (DataRow row in dtSaleReceiptDetailTaxDetails.Rows)
                            {
                                decimal taxAmount = Utility.GetDecimalFromObject(row["TaxAmount"]);
                                if (taxAmount > balance)
                                {
                                    row["TaxAmount"] = taxAmount + balance;

                                    sql = $"Update SaleReceiptDetailTaxDetails set TaxAmount = '{row["TaxAmount"]}' where SaleReceiptDetailTaxDetailID = '{row["SaleReceiptDetailTaxDetailID"]}';";

                                    RunQueryUpdate(sqlCommand, sql);

                                    break;

                                }
                            }
                        }

                        sql = string.Empty;
                        foreach (DataRow row in dtOLDSaleReceiptDetails.Rows)
                        {
                            decimal oldItemTax = Utility.GetDecimalFromObject(row["TaxAmount"]);
                            decimal oldExtendedPrice = Utility.GetDecimalFromObject(row["ExtendedPrice"]);
                            decimal newItemTax = Utility.GetDecimalFromObject(dtSaleReceiptDetailTaxDetails.Compute("SUM(TaxAmount)", $"SaleReceiptDetailID = '{row["SaleReceiptDetailID"]}'"));

                            balance = Math.Abs(oldItemTax - newItemTax);
                            if (balance != 0)
                            {
                                decimal ItemDiscountValue = Utility.GetDecimalFromObject(row["ItemDiscountValue"]) + balance;

                                row["ExtendedPrice"] = Utility.GetDecimalFromObject(row["ExtendedPrice"]) - balance;
                                row["TaxAmount"] = newItemTax;
                                row["DiscountCode"] = 1;
                                row["ItemDiscountValue"] = ItemDiscountValue;
                                row["ItemDiscountType"] = 2;
                                row["ItemdiscountRate"] = Math.Round(ItemDiscountValue / (Utility.GetDecimalFromObject(row["Quantity"]) * Utility.GetDecimalFromObject(row["Price"])) * 100, 13);

                                sql += $"Update SaleReceiptDetails set " +
                                    $" ExtendedPrice = {row["ExtendedPrice"]}, " +
                                    $" TaxAmount = '{row["TaxAmount"]}', " +
                                    $" DiscountCode = '{row["DiscountCode"]}', " +
                                    $" ItemDiscountType = '{row["ItemDiscountType"]}', " +
                                    $" ReasonCodeDiscountItem = '-105', " +
                                    $" ItemDiscountValue = '{row["ItemDiscountValue"]}', " +
                                    $" ItemdiscountRate = '{row["ItemdiscountRate"]}' " +
                                    $" where SaleReceiptDetailID = '{row["SaleReceiptDetailID"]}';";

                                sql += $"Update SaleReceiptDetailTaxDetails set ExtendedPrice = {row["ExtendedPrice"]} where SaleReceiptDetailID = '{row["SaleReceiptDetailID"]}';";
                            }

                        }
                        RunQueryUpdate(sqlCommand, sql);

                        var newDiscount = Utility.GetDecimalFromObject(dtOLDSaleReceiptDetails.Compute("SUM(ItemDiscountValue)", ""));
                        var oldDiscount = Utility.GetDecimalFromObject(dtSaleReceipts.Rows[0]["TotalDiscountAmount"]);
                        sql = $"update SaleReceipts set TaxAmount = '{newTotalTax}', ReturnCode = '-105', GlobalDiscountAmount = '{oldDiscount + newDiscount}', TotalDiscountAmount = '{oldDiscount + newDiscount}' where SaleReceiptID = '{dtSaleReceipts.Rows[0]["SaleReceiptID"]}';";
                        RunQueryUpdate(sqlCommand, sql);
                    }

                    IsSuccess = true;
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("HotFix_UpgradeTaxForTicket in ProcessForm", ex);
            }
        }

        public void HotFix_UpdownTaxForTicket()
        {
            try
            {

            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("HotFix_UpdownTaxForTicket in ProcessForm", ex);
            }
        }


        private void GetListTableInDatabaseBLogicPOS7()
        {
            try
            {
                CurrentTableInDatabaseBLogicPOS7 = new DataTable("Tables");

                DataTable dtSaleReceipts = new DataTable("SaleReceipts");

                using (SqlCommand sqlCommand = new SqlCommand())
                using (var conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();

                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;

                    sqlCommand.CommandText = $"SELECT TABLE_NAME " +
                        $"FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE' and TABLE_NAME in (" +
                        $"'SaleReceiptDetailTaxDetails'," +
                        $"'SaleReceiptServiceChargeTaxDetails'," +
                        $"'DeliveryDetails', " +
                        $"'PaymentRoleDetails'," +
                        $"'PaycorEmployees') ";
                    var reader = sqlCommand.ExecuteReader();
                    CurrentTableInDatabaseBLogicPOS7.Load(reader);
                    reader.Close();

                    sqlCommand.CommandText = "SELECT * FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'SaleReceipts'";
                    reader = sqlCommand.ExecuteReader();
                    dtSaleReceipts.Load(reader);
                    reader.Close();

                    ExistFinalGratuityInSaleReceipts = dtSaleReceipts.Select("COLUMN_NAME = 'FinalGratuity'", "")?.Length > 0;
                    ExistSVCFeeTaxAmountInSaleReceipts = dtSaleReceipts.Select("COLUMN_NAME = 'SVCFeeTaxAmount'", "")?.Length > 0;
                    ExistServiceFeeTaxAmountInSaleReceipts = dtSaleReceipts.Select("COLUMN_NAME = 'ServiceFeeTaxAmount'", "")?.Length > 0;
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("GetListTableInDatabaseBLogicPOS7", ex);
            }
        }

        /// <summary>
        /// Re-sync item types: lines of the date range with ItemGroupID 0 get their item's group. One set-based
        /// statement (atomic and short), instead of one update per item group.
        /// </summary>
        private void ReSyncItemType()
        {
            RunTicketTransaction(AuditLog.ActionName("ReSyncItemType"), (sqlCommand, merchantDb) =>
            {
                string groups = $"select distinct a.GroupID, c.ItemGroupID from SaleReceiptDetails a left join SaleReceipts b on a.SaleReceiptID = b.SaleReceiptID left join Items c on a.ItemID = c.ItemID" +
                    $" where (a.PriceInitial is null or a.PriceInitial = 'P') and a.ItemGroupID = '0' and b.StartDate >= '{Item_StartDate}' and b.StartDate <= '{Item_EndDate}' and c.ItemGroupID is not null";
                int groupCount = Query(sqlCommand, groups).Rows.Count;

                RunQueryUpdate(sqlCommand, $";with g as ({groups}) update d set ItemGroupID = g.ItemGroupID from SaleReceiptDetails d with (ROWLOCK) join g on d.GroupID = g.GroupID;");

                return new TxResult
                {
                    Summary = $"Re-synced item types for {groupCount} item group(s) of tickets started {Item_StartDate:MM/dd/yyyy} - {Item_EndDate:MM/dd/yyyy}",
                };
            });
        }

        private void EmployeePaycor_GetEmployees()
        {
            DataRow[] drs = null;
            DataTable dtEmployees = new DataTable("Employees");
            DataTable dtRoles = new DataTable("Roles");
            DataTable dtEmployeeRoles = new DataTable("EmployeeRoles");
            try
            {
                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();
                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;
                    sqlCommand.CommandText = "select EmployeeID, EmployeeCode, TRIM( EmployeeFirstName) + ' ' +  TRIM(EmployeeLastName) as EmployeeName, PaycorEmployeeID from Employees where EmployeeID > 0 and Enable = 0 order by EmployeeFirstName";

                    SqlDataReader reader = sqlCommand.ExecuteReader();
                    dtEmployees.Load(reader);
                    reader.Close();

                    sqlCommand.CommandText = "select RolesID, RolesName from Roles where IsDeleted = '0' or IsDeleted is null";
                    reader = sqlCommand.ExecuteReader();
                    dtRoles.Load(reader);
                    reader.Close();

                    sqlCommand.CommandText = "select * from EmployeeRoles where IsDeleted = '0' or IsDeleted is null";
                    reader = sqlCommand.ExecuteReader();
                    dtEmployeeRoles.Load(reader);
                    reader.Close();

                    dtEmployees.Columns.Add("RoleName", typeof(string));
                    foreach (DataRow item in dtEmployees.Rows)
                    {
                        drs = dtEmployeeRoles.Select($"EmployeeID = '{Utility.GetIntFromRow("EmployeeID", item)}'", "");
                        if (drs.Length > 0)
                        {
                            List<string> roleNames = new List<string>();
                            foreach (DataRow dr in drs)
                            {
                                int roleID = Utility.GetIntFromRow("RolesID", dr);
                                DataRow[] roleRows = dtRoles.Select($"RolesID = '{roleID}'", "");
                                if (roleRows.Length > 0)
                                {
                                    roleNames.Add(Utility.GetStringFromRow("RolesName", roleRows[0]));
                                }
                            }
                            item["RoleName"] = string.Join(", ", roleNames);
                        }
                    }

                    DataSetReturn = new DataSet();
                    DataSetReturn.Tables.Add(dtEmployees);
                    DataSetReturn.Tables.Add(dtRoles);
                    DataSetReturn.Tables.Add(dtEmployeeRoles);

                    drs = CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'PaycorEmployees'", "");
                    if (drs.Length > 0)
                    {
                        DataTable dtPaycorEmployees = new DataTable("PaycorEmployees");
                        sqlCommand.CommandText = "select * , FirstName + ' ' + LastName as EmployeeName from PaycorEmployees";
                        reader = sqlCommand.ExecuteReader();
                        dtPaycorEmployees.Load(reader);
                        reader.Close();
                        DataSetReturn.Tables.Add(dtPaycorEmployees);
                    }

                    IsSuccess = true;
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = "Error retrieving Employees data from Blogicpos7.";
                BLogicLogger.Exception("EmployeePaycor_GetEmployees", ex);
            }
        }

        private void EmployeePaycor_GetEmployeesFromPaycor()
        {
            try
            {
                DataTable dtEmployees = new DataTable("Employees");

                using (SqlCommand sqlCommand = new SqlCommand())
                using (var conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();

                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;

                    sqlCommand.CommandText = "select * from Employees where EmployeeID > 0 and Enable = 0 order by EmployeeFirstName desc";
                    var reader = sqlCommand.ExecuteReader();
                    dtEmployees.Load(reader);
                    reader.Close();

                    RunQueryUpdate(sqlCommand, "delete from PaycorEmployees");
                    RunQueryUpdate(sqlCommand, "update Employees set PaycorEmployeeID = ''");

                    string sql = $"select * from Configurations where ConfigurationName in (" +
                    $"'SystemConfigValue.PaycorRefreshToken'," +
                    $"'SystemConfigValue.PaycorClientID'," +
                    $"'SystemConfigValue.PaycorClientSecret'," +
                    $"'SystemConfigValue.PaycorAPImSubscriptionKey'," +
                    $"'SystemConfigValue.PaycorLegalEntityID'," +
                    $"'SystemConfigValue.EnableStream'," +
                    $"'SystemConfigValue.SevenShiftAccessToken'" +
                    $")";

                    sqlCommand.CommandText = sql;
                    reader = sqlCommand.ExecuteReader();
                    DataTable dtConfigurations = new DataTable("Configurations");
                    dtConfigurations.Load(reader);
                    reader.Close();

                    foreach (DataRow dr in dtConfigurations.Rows)
                    {
                        string name = Utility.GetStringFromRow("ConfigurationName", dr);
                        switch (name)
                        {
                            case "SystemConfigValue.PaycorRefreshToken":
                                Helper.PaycorRefreshToken = Utility.GetStringFromRow("ConfigurationValue", dr);
                                break;
                            case "SystemConfigValue.PaycorClientID":
                                Helper.PaycorClientID = Utility.GetStringFromRow("ConfigurationValue", dr);
                                break;
                            case "SystemConfigValue.PaycorClientSecret":
                                Helper.PaycorClientSecret = Utility.GetStringFromRow("ConfigurationValue", dr);
                                break;
                            case "SystemConfigValue.PaycorAPImSubscriptionKey":
                                Helper.PaycorAPImSubscriptionKey = Utility.GetStringFromRow("ConfigurationValue", dr);
                                break;
                            case "SystemConfigValue.PaycorLegalEntityID":
                                Helper.PaycorLegalEntityID = Utility.GetStringFromRow("ConfigurationValue", dr);
                                break;
                            default:
                                break;
                        }
                    }

                    HttpClientFactory factory = new HttpClientFactory();
                    bool resultGenerateAccessToken = factory.GeneratePaycorAccessToken().Result;

                    if (!resultGenerateAccessToken || string.IsNullOrWhiteSpace(Helper.PaycorAccessToken))
                    {
                        BLogicLogger.Error("=> Generate Access Token from Paycor Error -> Close Application ");
                        return;
                    }

                    try
                    {
                        BLogicLogger.Debug("=> Get Employee info from Paycor & Update to local parameter");

                        var urlParam = $"/v1/legalEntities/{Helper.PaycorLegalEntityID}/employees?include=Position";

                    RetryGetEmployee:
                        var paycorEmployees = factory.GetPaycorEmployees(urlParam).Result;

                        if (paycorEmployees?.records.Count > 0)
                        {
                            foreach (var employee in paycorEmployees.records)
                            {
                                DataRow[] drs = dtEmployees.Select($"EmployeeCode = '{employee.employeeNumber}' and isnull(PaycorEmployeeID,'') = ''", "");
                                if (drs.Length > 0)
                                {
                                    drs[0]["PaycorEmployeeID"] = employee.id;

                                    RunQueryUpdate(sqlCommand, $"Update Employees set PaycorEmployeeID = '{employee.id}' where EmployeeID = '{drs[0]["EmployeeID"]}'");
                                }

                                RunQueryUpdate(sqlCommand, $"insert into PaycorEmployees (PaycorEmployeeID,EmployeeNumber,AlternateEmployeeNumber,BadgeNumber,FirstName,LastName, JobTitle) " +
                                    $"values ('{employee.id}', '{employee.employeeNumber}', '{employee.alternateEmployeeNumber}', '{employee.badgeNumber}', '{employee.firstName}', '{employee.lastName}', '{employee.positionData?.jobTitle}' );");
                            }

                            if (paycorEmployees.hasMoreResults && !string.IsNullOrWhiteSpace(paycorEmployees.additionalResultsUrl))
                            {
                                urlParam = paycorEmployees.additionalResultsUrl;
                                goto RetryGetEmployee;
                            }
                        }
                        else
                        {
                            BLogicLogger.Error("=> Get Employees info from Paycor -> Return NULL or Empty data");
                            BLogicLogger.Error($"   URL Params: {urlParam}");
                        }

                    }
                    catch (Exception ex)
                    {
                        BLogicLogger.Error("Get EmployeeInfo From Paycor in FormMain", ex);
                    }

                    try
                    {
                        BLogicLogger.Debug("=> Get Employee info from Paycor & Update to local parameter");

                        var urlParam = $"/v1/legalEntities/{Helper.PaycorLegalEntityID}/employees?include=Position";

                    RetryGetEmployee2:
                        var paycorEmployees = factory.GetPaycorEmployees(urlParam).Result;

                        if (paycorEmployees?.records.Count > 0)
                        {
                            foreach (var employee in paycorEmployees.records)
                            {
                                DataRow[] drs = dtEmployees.Select($"EmployeeCode = '{employee.alternateEmployeeNumber}' and isnull(PaycorEmployeeID,'') = ''", "");
                                if (drs.Length > 0)
                                {
                                    drs[0]["PaycorEmployeeID"] = employee.id;

                                    RunQueryUpdate(sqlCommand, $"Update Employees set PaycorEmployeeID = '{employee.id}' where EmployeeID = '{drs[0]["EmployeeID"]}'");
                                }
                            }

                            if (paycorEmployees.hasMoreResults && !string.IsNullOrWhiteSpace(paycorEmployees.additionalResultsUrl))
                            {
                                urlParam = paycorEmployees.additionalResultsUrl;
                                goto RetryGetEmployee2;
                            }
                        }
                        else
                        {
                            BLogicLogger.Error("=> Get Employees info from Paycor -> Return NULL or Empty data");
                            BLogicLogger.Error($"   URL Params: {urlParam}");
                        }

                    }
                    catch (Exception ex)
                    {
                        BLogicLogger.Error("Get EmployeeInfo From Paycor in FormMain", ex);
                    }
                }

                IsSuccess = true;
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("GetListTableInDatabaseBLogicPOS7", ex);
            }
        }

        public void RefundFullAmount()
        {
            try
            {
                DataTable dtEmployee = new DataTable("Employees");
                DataTable dtRoles = new DataTable("Roles");

                DataTable dtBatch = new DataTable("TransactionDetail");

                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();
                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;

                    sqlCommand.CommandText = "select SaleReceiptNumber, TransactionStatusID from SaleReceipts where SaleReceiptID = @id";
                    sqlCommand.Parameters.Clear();
                    sqlCommand.Parameters.AddWithValue("@id", SaleReceiptID ?? string.Empty);
                    DataTable dtStatus = new DataTable();
                    using (SqlDataReader statusReader = sqlCommand.ExecuteReader())
                        dtStatus.Load(statusReader);
                    sqlCommand.Parameters.Clear();
                    if (dtStatus.Rows.Count == 0)
                    {
                        ErrorMessage = "Ticket not found.";
                        return;
                    }
                    string statusNow = Utility.GetStringFromRow("TransactionStatusID", dtStatus.Rows[0]);
                    if (!CanCloseStatus(statusNow))
                    {
                        ErrorMessage = CloseRefusedMessage(dtStatus.Rows[0]["SaleReceiptNumber"], statusNow);
                        return;
                    }

                    var sql = $"update SaleReceipts set TransactionStatusID = 'CLO' where SaleReceiptID = '{SaleReceiptID}'; ";

                    RunQueryUpdate(sqlCommand, sql);

                    sql = $"delete from PaymentRoleDetails SaleReceiptID = '{SaleReceiptID}'; ";

                    RunQueryUpdate(sqlCommand, sql);
                }

                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.Merchant_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();

                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;

                    var sql = $"select distinct BatchUnique from TransactionDetail where ISNULL(BatchUnique, '') <> '' and " +
                        $" ID in (select CreditCardTransactionID from {Helper.BLOGICPOS7_Name}.dbo.SaleReceiptPaymentDetails a where a.SaleReceiptID = '{SaleReceiptID}' and ISNULL(CreditCardTransactionID, '') <> '')";
                    sqlCommand.CommandText = sql;
                    SqlDataReader reader = sqlCommand.ExecuteReader();
                    dtBatch.Load(reader);
                    reader.Close();

                    sql = $"update TransactionDetail set BatchStatus = 'Closed', BatchUnique = '{Guid.Empty}' " +
                        $"where ID in (select CreditCardTransactionID from {Helper.BLOGICPOS7_Name}.dbo.SaleReceiptPaymentDetails a where a.SaleReceiptID = '{SaleReceiptID}' and ISNULL(CreditCardTransactionID, '') <> '')";

                    RunQueryUpdate(sqlCommand, sql);

                }

                foreach (DataRow item in dtBatch.Rows)
                {
                    UpdateBatchByBatchUnique(item["BatchUnique"]);
                }
                IsSuccess = true;

            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("CloseReceipt in ProcessForm", ex);
            }
        }

        public void RefundReceipt(string _saleReceiptID)
        {
            try
            {
                string sql = string.Empty;
                DataTable dtSaleReceiptPaymentDetails = new DataTable("Employees");
                DataTable dtRoles = new DataTable("Roles");

                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();
                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;

                    sql = $" update SaleReceipts set TransactionStatusID = 'VOID', ReturnCode = '-115' where SaleReceiptID = '{_saleReceiptID}'; ";

                    RunQueryUpdate(sqlCommand, sql);

                    DataRow[] drs = CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'PaymentRoleDetails'", "");
                    if (drs.Length > 0)
                    {
                        sql = $"delete from PaymentRoleDetails where SaleReceiptID = '{_saleReceiptID}'; ";

                        RunQueryUpdate(sqlCommand, sql);
                    }

                    sqlCommand.CommandText = $"select * from SaleReceiptPaymentDetails where SaleReceiptID = '{_saleReceiptID}'";
                    SqlDataReader reader = sqlCommand.ExecuteReader();
                    dtSaleReceiptPaymentDetails.Load(reader);
                    reader.Close();
                }

                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.Merchant_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();

                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;

                    foreach (DataRow item in dtSaleReceiptPaymentDetails.Rows)
                    {
                        if (Utility.GetIntFromRow("PaymentMethodID", item) == 2 &&
                            Utility.GetStringFromRow("CreditCardTransactionType", item).Contains("Sale"))
                        {
                            DataTable dtTransactionDetail = new DataTable("TransactionDetail");
                            sqlCommand.CommandText = $"select * from TransactionDetail where ID = '{item["CreditCardTransactionID"]}'";
                            var readerMerchant = sqlCommand.ExecuteReader();
                            dtTransactionDetail.Load(readerMerchant);
                            readerMerchant.Close();

                            if (dtTransactionDetail?.Rows.Count > 0)
                            {
                                sql = $"update MERCHANT.dbo.TransactionDetail set TranStatus = 'VOIDED' where ID = '{dtTransactionDetail.Rows[0]["ID"]}'";
                                RunQueryUpdate(sqlCommand, sql);

                                sql = GetSqlInsert(dtTransactionDetail);
                                SqlParameter[] parparms = GetCreateParameters(dtTransactionDetail);

                                int colCount = dtTransactionDetail.Columns.Count;

                                for (int i = 0; i < colCount; i++)
                                {
                                    if (i == 0)
                                        parparms[i].Value = Guid.NewGuid().ToString();
                                    else if (dtTransactionDetail.Columns[i].ColumnName == "TranType")
                                        parparms[i].Value = "VoidSale";
                                    else
                                        parparms[i].Value = dtTransactionDetail.Rows[0][i];
                                }

                                RunQueryUpdate(sqlCommand, sql, parparms);

                                if (!string.IsNullOrWhiteSpace(Utility.GetStringFromRow("BatchUnique", dtTransactionDetail.Rows[0])))
                                    UpdateBatchByBatchUnique(dtTransactionDetail.Rows[0]["BatchUnique"]);
                            }
                        }
                    }
                }

                IsSuccess = true;

            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("CloseReceipt in ProcessForm", ex);
            }
        }

        /// <summary>Void ticket: status VOID (-115), payment roles removed, card Sales voided - one transaction.</summary>
        public void VoidReceipt()
        {
            RunTicketTransaction(AuditLog.ActionName("VoidReceipt"), (sqlCommand, merchantDb) =>
                VoidOrCancel(sqlCommand, merchantDb, "VOID", "-115", deletePayments: false));
        }

        /// <summary>Cancel ticket: status CANR (-106), payment roles removed, card Sales voided, payments deleted - one transaction.</summary>
        public void CancelReceipt()
        {
            RunTicketTransaction(AuditLog.ActionName("CancelReceipt"), (sqlCommand, merchantDb) =>
                VoidOrCancel(sqlCommand, merchantDb, "CANR", "-106", deletePayments: true));
        }

        /// <summary>
        /// Shared body of Void / Cancel, run inside RunTicketTransaction: ticket status, PaymentRoleDetails, each card
        /// Sale set VOIDED with a VoidSale copy, its batch recalculated, and (Cancel) the payment rows deleted.
        /// </summary>
        private TxResult VoidOrCancel(SqlCommand sqlCommand, string merchantDb, string status, string returnCode, bool deletePayments)
        {
            DataTable receipt = Query(sqlCommand, $"select * from SaleReceipts with (UPDLOCK, ROWLOCK) where SaleReceiptID = '{SaleReceiptID}'");
            if (receipt.Rows.Count == 0)
            {
                ErrorMessage = "The ticket does not exist.";
                return null;
            }
            DataTable payments = Query(sqlCommand, $"select * from SaleReceiptPaymentDetails with (UPDLOCK, ROWLOCK) where SaleReceiptID = '{SaleReceiptID}'");

            string sql = $" update SaleReceipts set TransactionStatusID = '{status}', ReturnCode = '{returnCode}' where SaleReceiptID = '{SaleReceiptID}'; ";
            if (CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'PaymentRoleDetails'", "").Length > 0)
                sql += $"delete from PaymentRoleDetails where SaleReceiptID = '{SaleReceiptID}'; ";
            RunQueryUpdate(sqlCommand, sql);

            // Card Sales: VOIDED + a VoidSale copy (same as before), then their batches.
            List<string> voided = new List<string>();
            HashSet<string> batches = new HashSet<string>();
            foreach (DataRow item in payments.Rows)
            {
                if (Utility.GetIntFromRow("PaymentMethodID", item) != 2 || !Utility.GetStringFromRow("CreditCardTransactionType", item).Contains("Sale"))
                    continue;

                DataTable dtTransactionDetail = Query(sqlCommand, $"select * from {merchantDb}.dbo.TransactionDetail with (UPDLOCK, ROWLOCK) where ID = '{item["CreditCardTransactionID"]}'");
                dtTransactionDetail.TableName = "TransactionDetail";
                if (dtTransactionDetail.Rows.Count == 0)
                    continue;

                RunQueryUpdate(sqlCommand, $"update {merchantDb}.dbo.TransactionDetail with (ROWLOCK) set TranStatus = 'VOIDED' where ID = '{dtTransactionDetail.Rows[0]["ID"]}'");

                string insert = GetSqlInsert(dtTransactionDetail).Replace("INSERT INTO dbo.TransactionDetail", $"INSERT INTO {merchantDb}.dbo.TransactionDetail");
                SqlParameter[] parparms = GetCreateParameters(dtTransactionDetail);
                for (int i = 0; i < dtTransactionDetail.Columns.Count; i++)
                {
                    if (i == 0)
                        parparms[i].Value = Guid.NewGuid().ToString();
                    else if (dtTransactionDetail.Columns[i].ColumnName == "TranType")
                        parparms[i].Value = "VoidSale";
                    else
                        parparms[i].Value = dtTransactionDetail.Rows[0][i];
                }
                RunQueryUpdate(sqlCommand, insert, parparms);
                sqlCommand.Parameters.Clear();

                voided.Add(Utility.GetStringFromRow("Number", dtTransactionDetail.Rows[0]));
                string batch = Utility.GetStringFromRow("BatchUnique", dtTransactionDetail.Rows[0]);
                if (!string.IsNullOrWhiteSpace(batch))
                    batches.Add(batch);
            }
            foreach (string batch in batches)
                RecalculateBatch(sqlCommand, merchantDb, batch);

            if (deletePayments && payments.Rows.Count > 0)
                RunQueryUpdate(sqlCommand, $"delete from SaleReceiptPaymentDetails where SaleReceiptID = '{SaleReceiptID}'");

            DataRow ticket = receipt.Rows[0];
            return new TxResult
            {
                SaleReceiptID = SaleReceiptID,
                SaleReceiptNumber = ticket["SaleReceiptNumber"],
                Summary = $"Ticket #{ticket["SaleReceiptNumber"]} {ticket["TransactionStatusID"]} -> {status}" +
                    (voided.Count > 0 ? $", voided card transaction(s) {string.Join(", ", voided)}" : "") +
                    (deletePayments && payments.Rows.Count > 0 ? $", deleted {payments.Rows.Count} payment(s)" : ""),
                Before = new
                {
                    Ticket = AuditLog.Pick(ticket, "SaleReceiptNumber", "TransactionStatusID", "ReturnCode", "TotalAmount", "PaidAmount"),
                    Payments = payments.Rows.Cast<DataRow>().Select(r => AuditLog.Pick(r, "SaleReceiptPaymentDetailID", "PaymentMethodID", "AmountTendered", "Gratuity", "CreditCardTransactionID", "CreditCardTransactionType")).ToList(),
                },
                After = new { Ticket = new { TransactionStatusID = status, ReturnCode = returnCode }, VoidedCardTransactions = voided, PaymentsDeleted = deletePayments ? payments.Rows.Count : 0, RecalculatedBatches = batches.ToList() },
            };
        }

        private string GetSqlInsert(DataTable dt)
        {
            string strInsert = string.Empty;
            try
            {
                strInsert = "INSERT INTO dbo." + dt.TableName + " (";

                int colCount = dt.Columns.Count;
                for (int i = 0; i < colCount; i++)
                {
                    strInsert += "[" + dt.Columns[i].ColumnName.ToUpper() + "]";
                    if (i < colCount - 1)
                        strInsert += ", ";
                }
                strInsert += ") VALUES (";
                for (int i = 0; i < colCount; i++)
                {
                    strInsert += "@" + dt.Columns[i].ColumnName.ToUpper();
                    if (i < colCount - 1)
                        strInsert += ", ";
                }
                strInsert += "); ";
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("GetSqlInsert", ex);
            }
            return strInsert;
        }

        private SqlParameter[] GetCreateParameters(DataTable dt)
        {
            SqlParameter[] parms = null;
            try
            {
                int colCount = dt.Columns.Count;
                parms = new SqlParameter[colCount];
                for (int i = 0; i < colCount; i++)
                {
                    parms[i] = new SqlParameter("@" + dt.Columns[i].ColumnName.ToUpper(), ToDbType(dt.Columns[i].DataType));
                }

            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("GetCreateParameters", ex);
            }
            return parms;
        }

        public static SqlDbType ToDbType(System.Type type)
        {
            switch (type.Name)
            {
                case "String":
                    return SqlDbType.NVarChar;
                case "Int":
                    return SqlDbType.Int;
                case "Int32":
                    return SqlDbType.Int;
                case "Boolean":
                    return SqlDbType.Bit;
                case "Decimal":
                    return SqlDbType.Decimal;
                case "Double":
                    return SqlDbType.Money;
                case "DateTime":
                    return SqlDbType.DateTime;
                case "Byte":
                    return SqlDbType.TinyInt;
                case "Short":
                    return SqlDbType.SmallInt;
                case "Long":
                    return SqlDbType.BigInt;
                default:
                    throw new Exception("Can't convert to " + type.Name);
            }
        }

        /// <summary>
        /// Refunds the selected item lines of a finished ticket. Same rules as the hand-written partial refund
        /// scripts (ITT-7927, runbook [DB-11]), generalised:
        ///  - one transaction for POS and Merchant (same SQL instance, Merchant reached by name), so nothing is
        ///    ever half-applied;
        ///  - every check runs on fresh data inside that transaction before anything is written;
        ///  - SaleReceiptOriginalInfo is stamped before the first refund, exactly like the POS refund screen;
        ///  - lines: Status 2 / ReturnCode -113 (partial quantities are split, like the POS);
        ///  - header, the chosen payment and the card Sale move down by the refunded amount; MerchantFee is
        ///    re-prorated and the Sale's batch recalculated, a settled batch too (it stays Closed; the money is
        ///    given back on the host / PAX by IT support, separately);
        ///  - before COMMIT the result is checked against the numbers read at the start; any gap rolls back.
        /// Stops (nothing written) when the ticket is not FINISHED, a line was already refunded, a fee setup is
        /// not one the tool works out again, or the payment would go negative.
        /// </summary>
        public void PartialRefundItems()
        {
            try
            {
                // A deadlock or a lock wait > 5 s rolls the whole refund back; it is then simply run again.
                SqlSafety.RunWithRetry(PartialRefundItemsOnce);
                IsSuccess = true;
            }
            catch (RefundStop stop)
            {
                ErrorMessage = stop.Message;
                BLogicLogger.Error("PartialRefundItems stopped: " + stop.Message);
            }
            catch (Exception ex) when (SqlSafety.IsBusy(ex))
            {
                ErrorMessage = SqlSafety.BusyMessage;
                BLogicLogger.Exception("PartialRefundItems gave up after retries", ex);
            }
            catch (Exception ex)
            {
                ErrorMessage = ex.Message;
                BLogicLogger.Exception("PartialRefundItems in ProcessForm", ex);
            }
            finally
            {
                AuditLog.EndCapture();
            }
        }

        /// <summary>What a refund of the items in requestModel gives back, for the refund screen.</summary>
        public sealed class RefundPreview
        {
            /// <summary>Items before tax, their tax (with the cent the POS rounding moves), and the fees / charges that go with them.</summary>
            public decimal Items, Tax, Fees;
            /// <summary>What goes back to the customer: for a card, what the card transaction goes down by.</summary>
            public decimal Total;
            public bool IsCard;
            /// <summary>Why the refund would stop; null when it would go through these checks.</summary>
            public string Problem;
        }

        /// <summary>
        /// Works the refund in requestModel out the same way PartialRefundItems does (tax rounding, SVC fee, service
        /// charges) without writing anything: one read-only pass in a transaction that is rolled back.
        /// </summary>
        public RefundPreview PreviewPartialRefund()
        {
            RefundPreview preview = new RefundPreview();
            try
            {
                if (CurrentTableInDatabaseBLogicPOS7 == null)
                    GetListTableInDatabaseBLogicPOS7();
                string merchantDb = "[" + Helper.Merchant_Name.Replace("]", "]]") + "]";
                bool hasTaxDetails = CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'SaleReceiptDetailTaxDetails'", "").Length > 0;
                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    conn.Open();
                    SqlSafety.PrepareTransactionalSession(conn);
                    using (SqlTransaction transaction = conn.BeginTransaction())
                    using (SqlCommand sqlCommand = conn.CreateCommand())
                    {
                        sqlCommand.Transaction = transaction;
                        try
                        {
                            RefundCheck before = ReadRefundState(sqlCommand, merchantDb, hasTaxDetails);
                            if (before.Receipt == null || before.Payment == null)
                            {
                                preview.Problem = "Ticket or payment not found.";
                                return preview;
                            }
                            // Same stops as PartialRefundItemsOnce, in the same order.
                            string status = Utility.GetStringFromRow("TransactionStatusID", before.Receipt);
                            if (status != "FIN")
                                throw new RefundStop($"The ticket is {status}; only FINISHED tickets can be refunded.");
                            if (RowValue(before.Payment, "CoinDiscountAmount") != 0 || RowValue(before.Receipt, "CoinDiscountAmount") != 0)
                                throw new RefundStop("This payment has a coin discount (cash rounding). Refunding it needs a manual fix - contact TruongDS.");
                            decimal taxFix = PlanTaxRerounding(sqlCommand, before, hasTaxDetails).Sum(f => f.Delta);
                            decimal[] charged = ChargedRefund(before);
                            charged[0] -= taxFix;
                            charged[1] -= taxFix;
                            RefundFeePlan fees = PlanRefundFees(sqlCommand, before, charged[0], charged[1]);
                            decimal ticketDrop = fees != null ? fees.TicketDrop : charged[0];
                            decimal feeDrop = fees != null ? fees.SvcOld - fees.SvcNew : 0;
                            decimal paymentPaid = Utility.GetDecimalFromRow("AmountTendered", before.Payment) - RowValue(before.Payment, "AmountReturn");
                            if (paymentPaid - ticketDrop < 0)
                                throw new RefundStop($"The refund ({Utility.ConvertDecimalToMoneyString(ticketDrop)}) is more than the payment ({Utility.ConvertDecimalToMoneyString(paymentPaid)}).");
                            if (before.IsCard)
                            {
                                if (before.Sale == null)
                                    throw new RefundStop("The card transaction of this payment is not in the Merchant database.");
                                if (!string.Equals(Utility.GetStringFromRow("TranStatus", before.Sale), "ACTIVE", StringComparison.OrdinalIgnoreCase)
                                    || !string.IsNullOrWhiteSpace(Utility.GetStringFromRow("Returned", before.Sale)))
                                    throw new RefundStop("The card transaction is voided or already returned in the Merchant database.");
                                if (Utility.GetDecimalFromRow("Amount", before.Sale) - ticketDrop < 0)
                                    throw new RefundStop("The refund is more than the card transaction amount.");
                            }
                            preview.IsCard = before.IsCard;
                            preview.Items = charged[0] - charged[1];
                            preview.Tax = charged[1];
                            preview.Total = ticketDrop + (before.IsCard ? feeDrop : 0);
                            preview.Fees = preview.Total - charged[0];
                        }
                        finally
                        {
                            try { transaction.Rollback(); }
                            catch (Exception) { /* already rolled back by a failed read */ }
                        }
                    }
                }
            }
            catch (RefundStop stop)
            {
                preview.Problem = stop.Message;
            }
            catch (Exception ex)
            {
                preview.Problem = ex.Message;
                BLogicLogger.Exception("PreviewPartialRefund", ex);
            }
            return preview;
        }

        private void PartialRefundItemsOnce()
        {
            {
                string merchantDb = "[" + Helper.Merchant_Name.Replace("]", "]]") + "]";
                bool hasTaxDetails = CurrentTableInDatabaseBLogicPOS7.Select("TABLE_NAME = 'SaleReceiptDetailTaxDetails'", "").Length > 0;

                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    conn.Open();
                    SqlSafety.PrepareTransactionalSession(conn);
                    using (SqlTransaction transaction = conn.BeginTransaction())
                    using (SqlCommand sqlCommand = conn.CreateCommand())
                    {
                        sqlCommand.Transaction = transaction;
                        AuditLog.BeginCapture();
                        RefundCheck before = ReadRefundState(sqlCommand, merchantDb, hasTaxDetails);

                        // ---- guards: nothing has been written yet --------------------------------------------
                        DataRow receipt = before.Receipt;
                        DataRow payment = before.Payment;
                        if (receipt == null) throw new RefundStop("Ticket not found.");
                        if (payment == null) throw new RefundStop("Payment not found on this ticket.");

                        string status = Utility.GetStringFromRow("TransactionStatusID", receipt);
                        if (status != "FIN")
                            throw new RefundStop($"The ticket is {status}; only FINISHED tickets can be refunded.");

                        foreach (ObjectValues item in requestModel.objectValues)
                        {
                            DataRow line = before.Lines.Rows.Cast<DataRow>().FirstOrDefault(r => string.Equals(r["SaleReceiptDetailID"].ToString(), item.SaleReceiptDetailID?.ToString(), StringComparison.OrdinalIgnoreCase));
                            if (line == null || Utility.GetIntFromRow("Status", line) == 2 || !string.IsNullOrWhiteSpace(Utility.GetStringFromRow("ReturnCode", line)))
                                throw new RefundStop("An item was already refunded or removed. Reload the ticket and try again.");
                            if (Utility.GetDecimalFromRow("Quantity", line) != item.Quantity)
                                throw new RefundStop("An item changed since the list was opened. Reload the ticket and try again.");
                        }

                        if (RowValue(payment, "CoinDiscountAmount") != 0 || RowValue(receipt, "CoinDiscountAmount") != 0)
                            throw new RefundStop("This payment has a coin discount (cash rounding). Refunding it needs a manual fix - contact TruongDS.");
                        decimal refundTotal = requestModel.TotalAmount;
                        decimal refundTax = requestModel.TaxAmount;

                        // SVC fee, cash discount and service charges worked out again for what is left, exactly like the POS
                        // refund; null when the ticket has none. Stops (nothing written) for any setup the formulas were not
                        // checked against, or when they do not give back what is saved on the ticket now.
                        // Comp lines are not in the ticket total: only the charged lines give money back.
                        // The kept lines' tax is rounded again like the POS (SaleReceipt.CalculateTax); a cent it moves is part of the refund.
                        List<TaxFix> taxFixes = PlanTaxRerounding(sqlCommand, before, hasTaxDetails);
                        decimal taxFix = taxFixes.Sum(f => f.Delta);
                        decimal[] charged = ChargedRefund(before);
                        charged[0] -= taxFix;
                        charged[1] -= taxFix;
                        RefundFeePlan fees = PlanRefundFees(sqlCommand, before, charged[0], charged[1]);
                        // How much the ticket total and tax go down: the charged items, plus the service charges on them.
                        decimal ticketDrop = fees != null ? fees.TicketDrop : charged[0];
                        decimal taxDrop = fees != null ? fees.TaxDrop : charged[1];
                        // Cash: AmountTendered is the cash handed over and AmountReturn the change; what the payment really paid is the difference.
                        decimal paymentPaid = Utility.GetDecimalFromRow("AmountTendered", payment) - RowValue(payment, "AmountReturn");
                        if (paymentPaid - ticketDrop < 0)
                            throw new RefundStop($"The refund ({Utility.ConvertDecimalToMoneyString(ticketDrop)}) is more than the payment " +
                                $"({Utility.ConvertDecimalToMoneyString(paymentPaid)}).");

                        DataRow sale = before.Sale;
                        // Card batch already settled: refunded the same way as an open one (payment, Sale and batch go down, no
                        // negative payment row), the batch staying Closed. The money itself is given back on the host / PAX by
                        // IT support, separately; this only records it.
                        bool settled = false;
                        if (before.IsCard)
                        {
                            if (sale == null)
                                throw new RefundStop("The card transaction of this payment is not in the Merchant database.");
                            if (!string.Equals(Utility.GetStringFromRow("TranStatus", sale), "ACTIVE", StringComparison.OrdinalIgnoreCase)
                                || !string.IsNullOrWhiteSpace(Utility.GetStringFromRow("Returned", sale)))
                                throw new RefundStop("The card transaction is voided or already returned in the Merchant database.");
                            settled = string.Equals(Utility.GetStringFromRow("BatchStatus", sale), "Closed", StringComparison.OrdinalIgnoreCase);
                            if (Utility.GetDecimalFromRow("Amount", sale) - ticketDrop < 0)
                                throw new RefundStop("The refund is more than the card transaction amount.");
                        }

                        // ---- 1. original totals, stamped once before the first refund (as the POS does) ----------
                        if (receipt.Table.Columns.Contains("SaleReceiptOriginalInfo") && string.IsNullOrWhiteSpace(Utility.GetStringFromRow("SaleReceiptOriginalInfo", receipt)))
                        {
                            ExecuteLogged(sqlCommand, "update SaleReceipts set SaleReceiptOriginalInfo = @info where SaleReceiptID = @id and ISNULL(SaleReceiptOriginalInfo, '') = ''",
                                new SqlParameter("@info", BuildOriginalInfo(sqlCommand, receipt)),
                                new SqlParameter("@id", receipt["SaleReceiptID"]));
                        }

                        // ---- 2. lines --------------------------------------------------------------------------
                        // Like the POS (RegenerateDeletedGroupIdsAndBuildDetailIdList), the refunded rows of an item group
                        // get one new GroupID: they must never share it with rows that stay on the ticket, because the
                        // POS sums Final* per GroupID (UpdateFinalSaleReceipt) and would copy the kept totals onto them.
                        Dictionary<string, string> refundGroupIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (ObjectValues item in requestModel.objectValues)
                        {
                            DataRow line = before.Lines.Rows.Cast<DataRow>().First(r => string.Equals(r["SaleReceiptDetailID"].ToString(), item.SaleReceiptDetailID?.ToString(), StringComparison.OrdinalIgnoreCase));
                            string oldGroupID = Utility.GetStringFromRow("GroupID", line);
                            if (!refundGroupIds.TryGetValue(oldGroupID, out string refundGroupID))
                                refundGroupIds[oldGroupID] = refundGroupID = Guid.NewGuid().ToString();

                            if (item.IsPartialRefund)
                            {
                                SplitRefundedQuantity(sqlCommand, item, hasTaxDetails, refundGroupID);
                                continue;
                            }

                            int rows = ExecuteLoggedCount(sqlCommand, "update SaleReceiptDetails set ReturnCode = -113, Status = 2, GroupID = @g where SaleReceiptDetailID = @id and Status <> 2",
                                new SqlParameter("@g", refundGroupID),
                                new SqlParameter("@id", item.SaleReceiptDetailID));
                            if (rows != 1)
                                throw new RefundStop("An item was refunded at the same time by someone else. Nothing was changed.");

                            // SaleReceiptID first: it is the indexed column, so only this ticket's rows are read and locked.
                            if (hasTaxDetails)
                                ExecuteLogged(sqlCommand, "update SaleReceiptDetailTaxDetails set ReturnCode = -113, Status = 2 where SaleReceiptID = @sid and SaleReceiptDetailID = @id",
                                    new SqlParameter("@sid", receipt["SaleReceiptID"]),
                                    new SqlParameter("@id", item.SaleReceiptDetailID));
                        }

                        if (taxFixes.Count > 0)
                            ApplyTaxRerounding(sqlCommand, receipt["SaleReceiptID"], before.Lines, taxFixes);

                        // ---- 3. header ------------------------------------------------------------------------
                        decimal newTotal = Utility.GetDecimalFromRow("TotalAmount", receipt) - ticketDrop;
                        string headerSet = "TotalAmount = @total, PaidAmount = @paid, TaxAmount = @tax";
                        List<SqlParameter> headerParams = new List<SqlParameter>
                        {
                            new SqlParameter("@total", newTotal),
                            new SqlParameter("@paid", Utility.GetDecimalFromRow("PaidAmount", receipt) - ticketDrop),
                            new SqlParameter("@tax", Utility.GetDecimalFromRow("TaxAmount", receipt) - taxDrop),
                            new SqlParameter("@id", receipt["SaleReceiptID"]),
                        };
                        if (fees != null)
                        {
                            foreach (var column in fees.HeaderValues())
                            {
                                headerSet += $", [{column.Key}] = @h_{column.Key}";
                                headerParams.Add(new SqlParameter("@h_" + column.Key, column.Value));
                            }
                            if (fees.HasCharges && receipt.Table.Columns.Contains("ServiceChargeTaxCodeID"))
                            {
                                headerSet += ", ServiceChargeTaxCodeID = @h_scCode";
                                headerParams.Add(new SqlParameter("@h_scCode", fees.Charges.TaxCodeID));
                            }
                        }
                        ExecuteLogged(sqlCommand, $"update SaleReceipts set {headerSet} where SaleReceiptID = @id", headerParams.ToArray());

                        // Service charge tax rows, replaced like SaleReceipt_New.SaveServiceChargeTaxDetails.
                        if (fees != null && fees.HasCharges)
                            SaveServiceChargeTaxRows(sqlCommand, receipt["SaleReceiptID"], fees.Charges);

                        // ---- 4. the chosen payment -------------------------------------------------------------
                        // Like the POS refund: AmountTendered becomes what is still paid and the change is cleared.
                        decimal newTendered = paymentPaid - ticketDrop;
                        // Card fee recalculated like the POS refund; the payment and the card row keep the same value.
                        // A card fee the POS never worked out (no rate on the payment or in the store, nothing on the payment)
                        // was set by the web host on the card row (online orders keyed in carry a share of the total there).
                        // The POS formula would give 0: scale the host's fee with the card total instead, payment left alone.
                        bool hostCardFee = before.IsCard && IsHostCardFee(sqlCommand, payment, sale);
                        decimal? newFee = before.IsCard && !hostCardFee
                            ? RefundMerchantFee(sqlCommand, payment, sale, newTendered, fees != null ? fees.PaySvcNew : RowValue(payment, "SVCFeeAmount"))
                            : null;
                        decimal? newHostFee = null;
                        bool paymentHasFee = payment.Table.Columns.Contains("MerchantFee");
                        string paymentSet = "AmountTendered = @a";
                        List<SqlParameter> paymentParams = new List<SqlParameter>
                        {
                            new SqlParameter("@a", newTendered),
                            new SqlParameter("@id", payment["SaleReceiptPaymentDetailID"]),
                        };
                        if (RowValue(payment, "AmountReturn") != 0)
                            paymentSet += ", AmountReturn = 0";
                        if (newFee.HasValue && paymentHasFee)
                        {
                            paymentSet += ", MerchantFee = @fee";
                            paymentParams.Add(new SqlParameter("@fee", newFee.Value));
                        }
                        if (fees != null)
                            foreach (var column in fees.PaymentValues())
                            {
                                paymentSet += $", [{column.Key}] = @p_{column.Key}";
                                paymentParams.Add(new SqlParameter("@p_" + column.Key, column.Value));
                            }
                        ExecuteLogged(sqlCommand, $"update SaleReceiptPaymentDetails set {paymentSet} where SaleReceiptPaymentDetailID = @id", paymentParams.ToArray());

                        // The ticket's service charges, on the other payment that holds them (UpdateServiceCharge): only those
                        // columns change there, its amount and card fee stay.
                        if (fees?.HolderCharges != null && fees.HolderCharges.Count > 0)
                        {
                            List<SqlParameter> hp = new List<SqlParameter> { new SqlParameter("@id", fees.ChargeHolder["SaleReceiptPaymentDetailID"]) };
                            string hset = string.Join(", ", fees.HolderCharges.Select(v =>
                            {
                                hp.Add(new SqlParameter("@c_" + v.Key, v.Value));
                                return $"[{v.Key}] = @c_{v.Key}";
                            }));
                            ExecuteLogged(sqlCommand, $"update SaleReceiptPaymentDetails set {hset} where SaleReceiptPaymentDetailID = @id", hp.ToArray());
                        }

                        // ---- 5. card Sale (Sale and PreAuth alike) + its batch (a settled batch stays Closed) ------
                        if (before.IsCard)
                        {
                            decimal oldAmount = Utility.GetDecimalFromRow("Amount", sale);
                            decimal oldTotal = Utility.GetDecimalFromRow("Total", sale);
                            // The card is charged the ticket plus the SVC fee: it drops with the ticket and by what the fee went down.
                            decimal cardDrop = ticketDrop + (fees != null ? fees.SvcOld - fees.SvcNew : 0);
                            decimal newSaleTotal = oldTotal - cardDrop;
                            List<SqlParameter> p = new List<SqlParameter>
                            {
                                new SqlParameter("@amount", oldAmount - cardDrop),
                                new SqlParameter("@total", newSaleTotal),
                                new SqlParameter("@id", sale["ID"]),
                            };
                            string set = "Amount = @amount, Total = @total";
                            Action<string, decimal> follow = (column, value) =>
                            {
                                if (!sale.Table.Columns.Contains(column) || sale[column] == DBNull.Value) return;
                                set += $", [{column}] = @{column}";
                                p.Add(new SqlParameter("@" + column, value));
                            };
                            if (Utility.GetDecimalFromRow("AuthorizeAmount", sale) == oldAmount)
                                follow("AuthorizeAmount", oldAmount - cardDrop);
                            follow("SubTotal", Utility.GetDecimalFromRow("SubTotal", sale) - (charged[0] - charged[1]));
                            follow("TaxAmount", Utility.GetDecimalFromRow("TaxAmount", sale) - taxDrop);
                            follow("TotalAmount", Utility.GetDecimalFromRow("TotalAmount", sale) - ticketDrop);
                            if (newFee.HasValue)
                                follow("MerchantFee", newFee.Value);
                            if (hostCardFee)
                            {
                                newHostFee = ScaleHostCardFee(Utility.GetDecimalFromRow("MerchantFee", sale), oldTotal, newSaleTotal);
                                follow("MerchantFee", newHostFee.Value);
                            }
                            if (fees != null && fees.HasCharges)
                            {
                                // UpdateTransactionDetailForRefund: the service charges before tax (written even when empty, like the POS).
                                foreach (var charge in new Dictionary<string, decimal> { ["ServiceCharge"] = fees.Charges.Total, ["PartyServiceFeeAmount"] = fees.Charges.Party,
                                    ["AreaFeeAmount"] = fees.Charges.Area, ["ServiceFee"] = fees.Charges.Service, ["AutoGratuityAmount"] = fees.Charges.Auto })
                                {
                                    if (!sale.Table.Columns.Contains(charge.Key)) continue;
                                    set += $", [{charge.Key}] = @sc_{charge.Key}";
                                    p.Add(new SqlParameter("@sc_" + charge.Key, charge.Value));
                                }
                            }
                            if (fees != null)
                            {
                                // Same values the POS refund sends to Merchant (UpdateTransactionDetailForRefund).
                                if (sale.Table.Columns.Contains("SVCFee"))
                                {
                                    set += ", SVCFee = @svcFee";
                                    p.Add(new SqlParameter("@svcFee", fees.PaySvcNew));
                                }
                                if (sale.Table.Columns.Contains("SVCFeeTaxAmount"))
                                {
                                    set += ", SVCFeeTaxAmount = @svcFeeTax";
                                    p.Add(new SqlParameter("@svcFeeTax", fees.PaySvcTaxNew));
                                }
                            }
                            // The card info JSON keeps the SVC fee amounts and, as an amount, the card fee (MerchantFee = the row's MerchantFee).
                            string info = sale.Table.Columns.Contains("CreditCardInfo") ? Utility.GetStringFromRow("CreditCardInfo", sale) : null;
                            string newInfo = WithCardInfoFees(info, fees, RowValue(sale, "MerchantFee"), newHostFee ?? newFee);
                            if (newInfo != null)
                            {
                                set += ", CreditCardInfo = @cardInfo";
                                p.Add(new SqlParameter("@cardInfo", newInfo));
                            }

                            ExecuteLogged(sqlCommand, $"update {merchantDb}.dbo.TransactionDetail set {set} where ID = @id", p.ToArray());

                            // Paid with several cards, each card row repeats the ticket's totals and service charges: they
                            // follow on the others too, where they still repeat the chosen card's, as the POS refund leaves
                            // them (with or without fees). Their amounts, card fee and batch are theirs and stay. Return /
                            // VoidSale rows of earlier refunds are left alone. With one card nothing matches.
                            {
                                Dictionary<string, decimal> ticketWide = new Dictionary<string, decimal>();
                                Action<string, decimal> wide = (column, value) =>
                                {
                                    if (sale.Table.Columns.Contains(column) && sale[column] != DBNull.Value) ticketWide[column] = value;
                                };
                                wide("SubTotal", Utility.GetDecimalFromRow("SubTotal", sale) - (charged[0] - charged[1]));
                                wide("TaxAmount", Utility.GetDecimalFromRow("TaxAmount", sale) - taxDrop);
                                wide("TotalAmount", Utility.GetDecimalFromRow("TotalAmount", sale) - ticketDrop);
                                if (fees != null && fees.HasCharges)
                                {
                                    wide("ServiceCharge", fees.Charges.Total);
                                    wide("PartyServiceFeeAmount", fees.Charges.Party);
                                    wide("AreaFeeAmount", fees.Charges.Area);
                                    wide("ServiceFee", fees.Charges.Service);
                                    wide("AutoGratuityAmount", fees.Charges.Auto);
                                }
                                if (ticketWide.Count > 0)
                                {
                                    string match = string.Join(" and ", ticketWide.Keys.Select(c => $"ISNULL(t.[{c}], 0) = @o_{c}"));
                                    List<SqlParameter> op = new List<SqlParameter> { new SqlParameter("@rid", receipt["SaleReceiptID"]), new SqlParameter("@sid", sale["ID"]) };
                                    foreach (var column in ticketWide)
                                    {
                                        op.Add(new SqlParameter("@n_" + column.Key, column.Value));
                                        op.Add(new SqlParameter("@o_" + column.Key, RowValue(sale, column.Key)));
                                    }
                                    ExecuteLogged(sqlCommand, $"update t set {string.Join(", ", ticketWide.Keys.Select(c => $"[{c}] = @n_{c}"))} " +
                                        $"from {merchantDb}.dbo.TransactionDetail t join SaleReceiptPaymentDetails p on p.CreditCardTransactionID = t.ID " +
                                        $"where p.SaleReceiptID = @rid and t.ID <> @sid and ISNULL(t.TranType, '') not in ('Return', 'VoidSale') and {match}", op.ToArray());
                                }
                            }

                            string batchUnique = Utility.GetStringFromRow("BatchUnique", sale);
                            if (!string.IsNullOrWhiteSpace(batchUnique))
                                RecalculateBatch(sqlCommand, merchantDb, batchUnique);
                        }

                        // ---- 5b. card fee shared out again over the items left (POS AddOrUpdateItemMerchantFeeDetails) ----
                        List<string> breakdownGaps = RebuildMerchantFeeBreakdown(sqlCommand, receipt["SaleReceiptID"], hasTaxDetails);

                        // ---- 5c. as the POS refund ends: the cash discount shared over the lines again (CalculateCashDiscountPerItem),
                        // then the Final* report columns summed again per item group (UpdateFinalSaleReceipt) ----------------
                        if (fees != null && fees.CdPerItem)
                            ApplyCashDiscountPerItem(sqlCommand, receipt["SaleReceiptID"], fees.CdNew, newTotal);
                        RunPosFinalTotals(sqlCommand, receipt["SaleReceiptID"]);

                        // ---- 6. check the result against what was read at the start ------------------------------
                        RefundCheck after = ReadRefundState(sqlCommand, merchantDb, hasTaxDetails);
                        List<string> gaps = new List<string>(breakdownGaps);
                        Action<string, decimal, decimal> expect = (what, actual, expected) =>
                        {
                            if (Math.Abs(actual - expected) > 0.005m) gaps.Add($"{what}: {actual:0.00} (expected {expected:0.00})");
                        };
                        expect("Ticket total", Utility.GetDecimalFromRow("TotalAmount", after.Receipt), Utility.GetDecimalFromRow("TotalAmount", receipt) - ticketDrop);
                        expect("Ticket tax", Utility.GetDecimalFromRow("TaxAmount", after.Receipt), Utility.GetDecimalFromRow("TaxAmount", receipt) - taxDrop);
                        expect("Ticket paid", Utility.GetDecimalFromRow("PaidAmount", after.Receipt), Utility.GetDecimalFromRow("PaidAmount", receipt) - ticketDrop);
                        if (fees != null && fees.HasCharges)
                        {
                            // Ticket = kept lines + service charges + their tax, as the POS builds it.
                            expect("Ticket total = kept lines + service charges", Utility.GetDecimalFromRow("TotalAmount", after.Receipt), after.ChargedLinesTotal + fees.Charges.Total + fees.Charges.Tax);
                            expect("Ticket tax = kept lines tax + service charge tax", Utility.GetDecimalFromRow("TaxAmount", after.Receipt), after.ChargedLinesTax + fees.Charges.Tax);
                        }
                        expect("Kept lines (price + tax)", after.ActiveLinesTotal, before.ActiveLinesTotal - refundTotal + taxFix);
                        expect("Kept lines tax", after.ActiveLinesTax, before.ActiveLinesTax - refundTax + taxFix);
                        if (hasTaxDetails && before.ActiveTaxRowsTotal == before.ActiveLinesTax)
                            expect("Kept tax rows = kept lines tax", after.ActiveTaxRowsTotal, after.ActiveLinesTax);
                        decimal paidAfter = Utility.GetDecimalFromRow("AmountTendered", after.Payment) - RowValue(after.Payment, "AmountReturn");
                        expect("Payment", paidAfter, paymentPaid - ticketDrop);
                        expect("Payment change", RowValue(after.Payment, "AmountReturn"), 0);
                        decimal feeDrop = fees != null ? fees.SvcOld - fees.SvcNew : 0;
                        if (fees != null)
                        {
                            foreach (var column in fees.HeaderValues())
                                expect("Ticket " + column.Key, RowValue(after.Receipt, column.Key), column.Value);
                            foreach (var column in fees.PaymentValues())
                                expect("Payment " + column.Key, RowValue(after.Payment, column.Key), column.Value);
                            if (fees.CdPerItem && after.Lines.Columns.Contains("CashDiscountPerItem"))
                                expect("Lines cash discount = cash discount paid", after.Lines.Rows.Cast<DataRow>().Where(r => Utility.GetIntFromRow("Status", r) != 2)
                                    .Sum(r => RowValue(r, "CashDiscountPerItem")), RowValue(after.Receipt, "CashDiscountPaidAmount"));
                            if (fees.HolderCharges != null)
                            {
                                DataRow holderAfter = LoadRows(sqlCommand, "select * from SaleReceiptPaymentDetails where SaleReceiptPaymentDetailID = @id", fees.ChargeHolder["SaleReceiptPaymentDetailID"]).Rows[0];
                                foreach (var column in fees.HolderCharges)
                                    expect($"Payment {fees.ChargeHolder["SaleReceiptPaymentDetailID"]} {column.Key}", RowValue(holderAfter, column.Key), column.Value);
                                foreach (string column in new[] { "AmountTendered", "AmountReturn", "MerchantFee", "SVCFeeAmount", "CashDiscountAmount" })
                                    expect($"Payment {fees.ChargeHolder["SaleReceiptPaymentDetailID"]} {column} (unchanged)", RowValue(holderAfter, column), RowValue(fees.ChargeHolder, column));
                            }
                            // The saved ticket must come out of the POS formula again, as it did before the refund.
                            // SVC fee kept: it and the cash discount must be exactly as they were instead.
                            if (fees.KeepSvcFee)
                            {
                                foreach (string column in new[] { "SVCFeeAmount", "SVCFeeTaxAmount", "SVCFeePaidAmount", "SVCFeeTaxPaidAmount",
                                    "CashDiscountAmount", "CashDiscountTaxAmount", "CashDiscountPaidAmount", "CashDiscountTaxPaidAmount" })
                                    expect($"Ticket {column} (kept)", RowValue(after.Receipt, column), RowValue(receipt, column));
                                foreach (string column in new[] { "SVCFeeAmount", "SVCFeeTaxAmount", "CashDiscountAmount", "CashDiscountTaxAmount", "TaxAmountByPaymentModeTaxCustomFee" })
                                    expect($"Payment {column} (kept)", RowValue(after.Payment, column), RowValue(payment, column));
                            }
                            else
                            {
                                decimal[] again = fees.Rules.For(Utility.GetDecimalFromRow("TotalAmount", after.Receipt), Utility.GetDecimalFromRow("TaxAmount", after.Receipt));
                                // (Plus what an earlier refund kept of the SVC fee, which stays.)
                                expect("Ticket SVC fee = POS formula", RowValue(after.Receipt, "SVCFeeAmount"), again[0] + fees.KeptSvc);
                                expect("Ticket cash discount = POS formula", RowValue(after.Receipt, "CashDiscountAmount"), again[2] + fees.KeptCd);
                            }
                            if (fees.HasCharges && after.Receipt.Table.Columns.Contains("ServiceChargeTaxCodeID")
                                && (Utility.GetStringFromRow("ServiceChargeTaxCodeID", after.Receipt) ?? "").Trim() != fees.Charges.TaxCodeID)
                                gaps.Add($"Ticket ServiceChargeTaxCodeID: {Utility.GetStringFromRow("ServiceChargeTaxCodeID", after.Receipt)} (expected {fees.Charges.TaxCodeID})");
                        }
                        if (before.IsCard)
                        {
                            if (settled && !string.Equals(Utility.GetStringFromRow("BatchStatus", after.Sale), "Closed", StringComparison.OrdinalIgnoreCase))
                                gaps.Add("The settled card batch is no longer Closed");
                            expect("Card amount", Utility.GetDecimalFromRow("Amount", after.Sale), Utility.GetDecimalFromRow("Amount", sale) - ticketDrop - feeDrop);
                            expect("Card total", Utility.GetDecimalFromRow("Total", after.Sale), Utility.GetDecimalFromRow("Total", sale) - ticketDrop - feeDrop);
                            if (fees != null && after.Sale.Table.Columns.Contains("SVCFee"))
                                expect("Card SVC fee = payment SVC fee", RowValue(after.Sale, "SVCFee"), RowValue(after.Payment, "SVCFeeAmount"));
                            // The e-receipt pairs the POS payment with the card row: keep that link exactly as it was
                            // (card amount = payment + SVC fee, so it moves with the fee).
                            decimal linkBefore = Utility.GetDecimalFromRow("Amount", sale) - paymentPaid;
                            decimal linkAfter = Utility.GetDecimalFromRow("Amount", after.Sale) - paidAfter;
                            expect("Card amount - payment", linkAfter, linkBefore - feeDrop);
                            if (newFee.HasValue && paymentHasFee)
                            {
                                expect("Payment merchant fee", Utility.GetDecimalFromRow("MerchantFee", after.Payment), newFee.Value);
                                if (after.Sale.Table.Columns.Contains("MerchantFee") && after.Sale["MerchantFee"] != DBNull.Value)
                                    expect("Card merchant fee = payment merchant fee", Utility.GetDecimalFromRow("MerchantFee", after.Sale), Utility.GetDecimalFromRow("MerchantFee", after.Payment));
                            }
                            if (newHostFee.HasValue)
                            {
                                expect("Card merchant fee (set by the web host, scaled with the total)", Utility.GetDecimalFromRow("MerchantFee", after.Sale), newHostFee.Value);
                                expect("Payment merchant fee (the POS has none)", RowValue(after.Payment, "MerchantFee"), 0);
                            }
                        }
                        foreach (var regrouped in refundGroupIds)
                        {
                            // Refunded rows never share a GroupID with rows that stay on the ticket.
                            int mixed = after.Lines.Rows.Cast<DataRow>().Count(r => Utility.GetStringFromRow("GroupID", r) == regrouped.Value && Utility.GetIntFromRow("Status", r) != 2);
                            if (mixed > 0)
                                gaps.Add($"{mixed} kept line(s) ended up in the refunded group {regrouped.Value}");
                        }
                        if (gaps.Count > 0)
                            throw new RefundStop("The refund did not add up, nothing was changed:" + Environment.NewLine + string.Join(Environment.NewLine, gaps));

                        // ---- 7. audit row, in the same transaction as the refund -----------------------------------
                        HashSet<string> groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        List<string> refunded = new List<string>();
                        foreach (ObjectValues item in requestModel.objectValues)
                        {
                            DataRow line = before.Lines.Rows.Cast<DataRow>().First(r => string.Equals(r["SaleReceiptDetailID"].ToString(), item.SaleReceiptDetailID?.ToString(), StringComparison.OrdinalIgnoreCase));
                            string oldGroupID = Utility.GetStringFromRow("GroupID", line);
                            groups.Add(oldGroupID);
                            groups.Add(refundGroupIds[oldGroupID]);
                            refunded.Add($"{Utility.GetStringFromRow("Description", line)} x{item.RefundQuantity:0.##}" + (item.IsPartialRefund ? $" of {item.Quantity:0.##}" : ""));
                        }
                        Func<RefundCheck, object> snapshot = s => new
                        {
                            Ticket = AuditLog.Pick(s.Receipt, "SaleReceiptNumber", "TransactionStatusID", "TotalAmount", "TaxAmount", "PaidAmount", "SaleReceiptOriginalInfo",
                                "SVCFeeAmount", "SVCFeeTaxAmount", "SVCFeePaidAmount", "SVCFeeTaxPaidAmount", "CashDiscountAmount", "CashDiscountTaxAmount", "CashDiscountPaidAmount", "CashDiscountTaxPaidAmount",
                                "SalesOrderFee", "PartyServiceFeeAmount", "PartyServiceFeeTaxAmount", "AreaFeeAmount", "AreaFeeTaxAmount", "ServiceFee", "ServiceFeeTaxAmount",
                                "ServiceChargeTaxAmount", "ServiceChargeTaxCodeID", "ServiceChargeTaxRate"),
                            Payment = AuditLog.Pick(s.Payment, "SaleReceiptPaymentDetailID", "PaymentMethodID", "AmountTendered", "AmountReturn", "MerchantFee", "CreditCardTransactionID", "CreditCardTransactionType",
                                "SVCFeeAmount", "SVCFeeTaxAmount", "CashDiscountAmount", "CashDiscountTaxAmount", "TaxAmountByPaymentModeTaxCustomFee", "IsCalculateTaxCustomFee",
                                "PaidServiceFee", "PartyServiceFeeAmount", "AreaFeeAmount", "ServiceFee", "SVCFeeForServiceCharge", "MerchantFeeForPartyServiceFeeAmount",
                                "MerchantFeeForAreaFeeAmount", "MerchantFeeForServiceFee"),
                            CardTransaction = s.IsCard ? AuditLog.Pick(s.Sale, "ID", "Number", "TranType", "Amount", "Total", "AuthorizeAmount", "SubTotal", "TaxAmount", "TotalAmount", "MerchantFee", "SVCFee", "SVCFeeTaxAmount",
                                "ServiceCharge", "PartyServiceFeeAmount", "AreaFeeAmount", "ServiceFee", "BatchUnique", "BatchTotal") : null,
                            Lines = s.Lines.Rows.Cast<DataRow>().Where(r => groups.Contains(Utility.GetStringFromRow("GroupID", r)))
                                .Select(r => AuditLog.Pick(r, "SaleReceiptDetailID", "Description", "Quantity", "ExtendedPrice", "TaxAmount", "Status", "ReturnCode")).ToList(),
                        };
                        string summary = $"Refunded {string.Join(", ", refunded)}: {Utility.ConvertDecimalToMoneyString(refundTotal)} (tax {Utility.ConvertDecimalToMoneyString(refundTax)}) " +
                            $"from payment {payment["SaleReceiptPaymentDetailID"]}" + (before.IsCard ? $", card transaction {Utility.GetStringFromRow("Number", sale)}" : "") +
                            (settled ? $" (card batch {Utility.GetStringFromRow("BatchUnique", sale)} already settled: recalculated, still Closed)" : "") +
                            (taxFix != 0 ? $"; tax of the kept lines rounded again like the POS: {taxFix:+0.00;-0.00}" : "") +
                            (fees != null ? $"; ticket {Utility.ConvertDecimalToMoneyString(fees.TotalOld)} -> {Utility.ConvertDecimalToMoneyString(fees.TotalNew)}" : "") +
                            (fees != null && fees.KeepSvcFee ? $"; SVC fee not refunded, kept at {Utility.ConvertDecimalToMoneyString(fees.SvcOld)}" :
                            fees != null && fees.HasCardFees ? $"; SVC fee {Utility.ConvertDecimalToMoneyString(fees.SvcOld)} -> {Utility.ConvertDecimalToMoneyString(fees.SvcNew)}" +
                                (fees.KeptSvc != 0 ? $" (still keeps {Utility.ConvertDecimalToMoneyString(fees.KeptSvc)} not refunded before)" : "") + ", " +
                                $"cash discount {Utility.ConvertDecimalToMoneyString(fees.CdOld)} -> {Utility.ConvertDecimalToMoneyString(fees.CdNew)}" : "") +
                            (fees != null && fees.HasCharges ? $"; service charges now {Utility.ConvertDecimalToMoneyString(fees.Charges.Total)} + tax {Utility.ConvertDecimalToMoneyString(fees.Charges.Tax)}" : "") +
                            (newHostFee.HasValue ? $"; card merchant fee set by the web host {Utility.ConvertDecimalToMoneyString(Utility.GetDecimalFromRow("MerchantFee", sale))} -> " +
                                $"{Utility.ConvertDecimalToMoneyString(newHostFee.Value)} (scaled with the card total)" : "");
                        AuditLog.Write(sqlCommand, "Refund items", receipt["SaleReceiptID"], receipt["SaleReceiptNumber"], summary,
                            snapshot(before), snapshot(after), AuditLog.EndCapture());

                        transaction.Commit();
                    }
                }
            }
        }

        /// <summary>What a transactional action reports for its audit row.</summary>
        private sealed class TxResult
        {
            public object SaleReceiptID;
            public object SaleReceiptNumber;
            public string Summary;
            public object Before;
            public object After;
        }

        /// <summary>
        /// Runs one user action as ONE transaction on ONE POS connection: the Merchant database is reached by name
        /// (<paramref name="body"/> gets the quoted name), so POS and Merchant changes are saved together or not at
        /// all. The body must use only the given command (never open its own connection) and may return null to stop
        /// without saving (set ErrorMessage first). Adds the audit row, commits, and retries on deadlock / lock timeout.
        /// </summary>
        private void RunTicketTransaction(string action, Func<SqlCommand, string, TxResult> body)
        {
            try
            {
                bool saved = false;
                SqlSafety.RunWithRetry(() =>
                {
                    saved = false;
                    string merchantDb = "[" + Helper.Merchant_Name.Replace("]", "]]") + "]";
                    using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                    {
                        conn.Open();
                        SqlSafety.PrepareTransactionalSession(conn);
                        using (SqlTransaction transaction = conn.BeginTransaction())
                        using (SqlCommand cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = transaction;
                            cmd.CommandType = CommandType.Text;
                            AuditLog.BeginCapture();

                            TxResult result = body(cmd, merchantDb);
                            if (result == null)
                            {
                                AuditLog.EndCapture();
                                return; // nothing saved: the transaction is rolled back on dispose
                            }

                            AuditLog.Write(cmd, action, result.SaleReceiptID, result.SaleReceiptNumber, result.Summary, result.Before, result.After, AuditLog.EndCapture());
                            transaction.Commit();
                            saved = true;
                        }
                    }
                });
                IsSuccess = saved;
            }
            catch (Exception ex) when (SqlSafety.IsBusy(ex))
            {
                ErrorMessage = SqlSafety.BusyMessage;
                BLogicLogger.Exception(action + " gave up after retries", ex);
            }
            catch (Exception ex)
            {
                if (string.IsNullOrWhiteSpace(ErrorMessage))
                    ErrorMessage = $"{action} failed, nothing was changed.{Environment.NewLine}{ex.Message}";
                BLogicLogger.Exception(action + " in ProcessForm", ex);
            }
            finally
            {
                AuditLog.EndCapture();
            }
        }

        /// <summary>Service charge fields of the ticket, its payment and card transaction, for the audit row.</summary>
        private object ServiceChargeSnapshot(SqlCommand cmd, string merchantDb)
        {
            string id = requestModel.serviceChargesValues.SaleReceiptID;
            DataRow receipt = Query(cmd, $"select * from SaleReceipts where SaleReceiptID = '{id}'").Rows.Cast<DataRow>().FirstOrDefault();
            DataRow payment = Query(cmd, $"select * from SaleReceiptPaymentDetails where SaleReceiptID = '{id}'").Rows.Cast<DataRow>().FirstOrDefault();
            string card = payment == null ? "" : Utility.GetStringFromRow("CreditCardTransactionID", payment);
            DataRow sale = string.IsNullOrWhiteSpace(card) ? null
                : Query(cmd, $"select * from {merchantDb}.dbo.TransactionDetail where ID = '{card}'").Rows.Cast<DataRow>().FirstOrDefault();
            return new
            {
                Ticket = AuditLog.Pick(receipt, "SaleReceiptNumber", "TotalAmount", "PaidAmount", "TaxAmount", "SalesOrderFee", "ServiceChargeTaxAmount",
                    "PartyServiceFeeAmount", "PartyServiceFeeTaxAmount", "AreaFeeAmount", "AreaFeeTaxAmount", "AutoGratuityAmount", "AutoGratuityTaxAmount", "ServiceFee", "ServiceFeeTaxAmount"),
                Payment = AuditLog.Pick(payment, "SaleReceiptPaymentDetailID", "AmountTendered", "PaidServiceFee", "PartyServiceFeeAmount", "PartyServiceFeeTaxAmount",
                    "SVCFeeForServiceCharge", "SVCFeeForPartyServiceFeeAmount", "MerchantFee", "MerchantFeeForPartyServiceFeeAmount"),
                CardTransaction = AuditLog.Pick(sale, "ID", "Number", "Amount", "AuthorizeAmount", "Total", "SVCFee", "MerchantFee", "TaxAmount", "TotalAmount", "BatchUnique", "BatchTotal"),
            };
        }

        /// <summary>Rows of a query run on the transaction's command (POS or "[Merchant].dbo." names).</summary>
        private static DataTable Query(SqlCommand cmd, string sql)
        {
            DataTable table = new DataTable();
            cmd.Parameters.Clear();
            cmd.CommandText = sql;
            using (SqlDataReader reader = cmd.ExecuteReader())
                table.Load(reader);
            return table;
        }

        /// <summary>A refund rule was not met; the message is shown to the user as is.</summary>
        private sealed class RefundStop : Exception
        {
            public RefundStop(string message) : base(message) { }
        }

        /// <summary>Snapshot of everything a refund touches, read inside the refund transaction.</summary>
        private sealed class RefundCheck
        {
            public DataRow Receipt;
            public DataRow Payment;
            public DataRow Sale;
            public DataTable Lines;
            public bool IsCard;
            public decimal ActiveLinesTotal;
            public decimal ActiveLinesTax;
            public decimal ActiveTaxRowsTotal;
            /// <summary>Kept lines that are charged (not comp): what the ticket total is made of.</summary>
            public decimal ChargedLinesTotal;
            public decimal ChargedLinesTax;
        }

        private static bool IsComp(DataRow line)
        {
            return line.Table.Columns.Contains("IsCompItem") && line["IsCompItem"] != DBNull.Value && Convert.ToBoolean(line["IsCompItem"]);
        }

        /// <summary>
        /// The money part of the refund: a comp line keeps its price on the row but is not in the ticket total
        /// (the POS leaves it out of TotalAmount), so refunding it gives no money back.
        /// </summary>
        private decimal[] ChargedRefund(RefundCheck before)
        {
            decimal total = 0, tax = 0;
            foreach (ObjectValues item in requestModel.objectValues)
            {
                DataRow line = before.Lines.Rows.Cast<DataRow>().FirstOrDefault(r => string.Equals(r["SaleReceiptDetailID"].ToString(), item.SaleReceiptDetailID?.ToString(), StringComparison.OrdinalIgnoreCase));
                if (line != null && IsComp(line))
                    continue;
                total += item.RefundExtendedPrice + item.RefundTaxAmount;
                tax += item.RefundTaxAmount;
            }
            return new[] { total, tax };
        }

        private RefundCheck ReadRefundState(SqlCommand sqlCommand, string merchantDb, bool hasTaxDetails)
        {
            RefundCheck state = new RefundCheck();
            // UPDLOCK: the rows stay ours until COMMIT, so nobody can refund the same lines in between.
            DataTable receipt = LoadRows(sqlCommand, "select * from SaleReceipts with (UPDLOCK, ROWLOCK) where SaleReceiptID = @id", requestModel.SaleReceiptID);
            state.Receipt = receipt.Rows.Count > 0 ? receipt.Rows[0] : null;

            DataTable payment = LoadRows(sqlCommand, "select * from SaleReceiptPaymentDetails with (UPDLOCK, ROWLOCK) where SaleReceiptPaymentDetailID = @id", requestModel.SaleReceiptPaymentDetailID);
            state.Payment = payment.Rows.Count > 0 && string.Equals(payment.Rows[0]["SaleReceiptID"].ToString(), requestModel.SaleReceiptID, StringComparison.OrdinalIgnoreCase)
                ? payment.Rows[0] : null;

            state.Lines = LoadRows(sqlCommand, "select * from SaleReceiptDetails with (UPDLOCK, ROWLOCK) where SaleReceiptID = @id", requestModel.SaleReceiptID);
            foreach (DataRow line in state.Lines.Rows)
            {
                if (Utility.GetIntFromRow("Status", line) == 2) continue;
                state.ActiveLinesTotal += Utility.GetDecimalFromRow("ExtendedPrice", line) + Utility.GetDecimalFromRow("TaxAmount", line);
                state.ActiveLinesTax += Utility.GetDecimalFromRow("TaxAmount", line);
                if (IsComp(line)) continue;
                state.ChargedLinesTotal += Utility.GetDecimalFromRow("ExtendedPrice", line) + Utility.GetDecimalFromRow("TaxAmount", line);
                state.ChargedLinesTax += Utility.GetDecimalFromRow("TaxAmount", line);
            }

            if (hasTaxDetails)
            {
                DataTable tax = LoadRows(sqlCommand, "select TaxAmount, Status from SaleReceiptDetailTaxDetails where SaleReceiptID = @id", requestModel.SaleReceiptID);
                foreach (DataRow row in tax.Rows)
                    if (Utility.GetIntFromRow("Status", row) != 2)
                        state.ActiveTaxRowsTotal += Utility.GetDecimalFromRow("TaxAmount", row);
            }

            string cardID = state.Payment == null ? "" : Utility.GetStringFromRow("CreditCardTransactionID", state.Payment);
            state.IsCard = state.Payment != null && Utility.GetIntFromRow("PaymentMethodID", state.Payment) == 2 && !string.IsNullOrWhiteSpace(cardID);
            if (state.IsCard)
            {
                DataTable sale = LoadRows(sqlCommand, $"select * from {merchantDb}.dbo.TransactionDetail with (UPDLOCK, ROWLOCK) where ID = @id", cardID);
                state.Sale = sale.Rows.Count > 0 ? sale.Rows[0] : null;
            }
            return state;
        }

        /// <summary>
        /// Card fee after the refund, worked out like the POS refund (RedistributeRefundPaymentsForSelectedPayment →
        /// Configuration.CalculateMerchantFee): round((AmountTendered + SVCFeeAmount + Gratuity) × MerchantFeePercent / 100, 2),
        /// 0 when that amount is 0 or less; the store rate (CreditCardConfigValue.MerchantFee) when the payment has no percent.
        /// Null (fees left alone) when neither the payment nor the card row carries a fee, so a fee is never invented.
        /// </summary>
        /// <summary>
        /// The POS shares the card fee out over the items again after a refund (SaleReceipt_New.AddOrUpdateItemMerchantFeeDetails,
        /// PS-2528). Same allocation here, inside the refund transaction: the ticket's three breakdown tables are cleared and each
        /// payment's item + tax fee is split by ExtendedPrice / TaxAmount of the lines still on the ticket, the rounding cent going
        /// to the last line by Range. Returns what did not add up. Nothing is done on databases without the breakdown tables.
        /// </summary>
        private static List<string> RebuildMerchantFeeBreakdown(SqlCommand cmd, object saleReceiptID, bool hasTaxDetails)
        {
            List<string> gaps = new List<string>();
            cmd.Parameters.Clear();
            cmd.CommandText = "select case when object_id('SaleReceiptDetailMerchantFeeDetails') is not null and object_id('SaleReceiptDetailTaxMerchantFeeDetails') is not null " +
                "and object_id('SaleReceiptDetailCustomFeeMerchantFeeDetails') is not null then 1 else 0 end";
            if (Convert.ToInt32(cmd.ExecuteScalar()) != 1)
                return gaps;

            DataTable payments = LoadRows(cmd, "select * from SaleReceiptPaymentDetails where SaleReceiptID = @id", saleReceiptID);
            DataTable items = LoadRows(cmd, "select SaleReceiptDetailID, ItemID, ISNULL(ExtendedPrice, 0) ExtendedPrice, [Range] from SaleReceiptDetails " +
                "where SaleReceiptID = @id and Status not in (2, 98) and ISNULL(ExtendedPrice, 0) <> 0", saleReceiptID);
            DataTable taxes = hasTaxDetails
                ? LoadRows(cmd, "select SaleReceiptDetailTaxDetailID, SaleReceiptDetailID, ItemID, TaxCodeID, ISNULL(TaxRate, 0) TaxRate, ISNULL(TaxAmount, 0) TaxAmount, [Range] " +
                    "from SaleReceiptDetailTaxDetails where SaleReceiptID = @id and Status not in (2, 98) and ISNULL(TaxAmount, 0) <> 0", saleReceiptID)
                : new DataTable();

            decimal netExt = items.Rows.Cast<DataRow>().Sum(r => Utility.GetDecimalFromRow("ExtendedPrice", r));
            decimal netTax = taxes.Rows.Cast<DataRow>().Sum(r => Utility.GetDecimalFromRow("TaxAmount", r));
            int baseSign = netExt + netTax < 0 ? -1 : 1;
            decimal totalExt = netExt * baseSign;
            decimal totalTax = netTax * baseSign;
            decimal totalBase = totalExt + totalTax;

            List<string> itemValues = new List<string>(), taxValues = new List<string>(), customValues = new List<string>();
            Dictionary<long, decimal> expected = new Dictionary<long, decimal>();
            foreach (DataRow pr in payments.Rows)
            {
                decimal budget = RowValue(pr, "MerchantFee") - RowValue(pr, "MerchantFeeForTip") - RowValue(pr, "MerchantFeeForServiceFee")
                    - RowValue(pr, "MerchantFeeForAreaFeeAmount") - RowValue(pr, "MerchantFeeForPartyServiceFeeAmount") - RowValue(pr, "MerchantFeeForAutoGratuityAmount")
                    - RowValue(pr, "MerchantFeeForServiceFeeTaxAmount") - RowValue(pr, "MerchantFeeForAreaFeeTaxAmount")
                    - RowValue(pr, "MerchantFeeForPartyServiceFeeTaxAmount") - RowValue(pr, "MerchantFeeForAutoGratuityTaxAmount");
                if (budget <= 0)
                    continue;

                long pid = Convert.ToInt64(pr["SaleReceiptPaymentDetailID"]);
                decimal rate = RowValue(pr, "MerchantFeePercent");

                decimal customBaseSigned = RowValue(pr, "SVCFeeAmount") - RowValue(pr, "SVCFeeForServiceCharge");
                decimal customBase = Math.Max(customBaseSigned * baseSign, 0);
                decimal customFee = 0;
                if (customBase > 0 && totalBase + customBase > 0)
                    customFee = Math.Min(PosRoundUp(budget * customBase / (totalBase + customBase)), budget);
                if (customFee != 0)
                    customValues.Add($"(NEWID(), @id, {pid}, {Inv(customBaseSigned)}, {Inv(customFee * baseSign)}, {Inv(rate)}, GETDATE())");

                decimal forItemTax = budget - customFee;
                decimal shared = customFee;
                if (totalBase > 0 && forItemTax > 0)
                {
                    decimal itemBudget, taxBudget;
                    if (totalExt <= 0) { itemBudget = 0; taxBudget = forItemTax; }
                    else if (totalTax <= 0) { itemBudget = forItemTax; taxBudget = 0; }
                    else
                    {
                        itemBudget = Math.Min(PosRoundUp(forItemTax * totalExt / totalBase), forItemTax);
                        taxBudget = forItemTax - itemBudget;
                    }

                    decimal[] itemFees = SplitFee(items, "ExtendedPrice", totalExt, itemBudget, baseSign);
                    for (int i = 0; i < itemFees.Length; i++)
                    {
                        if (itemFees[i] == 0) continue;
                        DataRow r = items.Rows[i];
                        itemValues.Add($"(NEWID(), @id, '{r["SaleReceiptDetailID"]}', {pid}, {GuidOrNull(r["ItemID"])}, {Inv(Utility.GetDecimalFromRow("ExtendedPrice", r))}, " +
                            $"{Inv(itemFees[i] * baseSign)}, {Inv(rate)}, GETDATE())");
                    }

                    decimal[] taxFees = SplitFee(taxes, "TaxAmount", totalTax, taxBudget, baseSign);
                    for (int i = 0; i < taxFees.Length; i++)
                    {
                        if (taxFees[i] == 0) continue;
                        DataRow r = taxes.Rows[i];
                        string taxCode = Utility.GetStringFromRow("TaxCodeID", r);
                        taxValues.Add($"(NEWID(), @id, '{r["SaleReceiptDetailID"]}', '{r["SaleReceiptDetailTaxDetailID"]}', {pid}, {GuidOrNull(r["ItemID"])}, " +
                            $"{(string.IsNullOrEmpty(taxCode) ? "NULL" : "'" + taxCode.Replace("'", "''") + "'")}, {Inv(Utility.GetDecimalFromRow("TaxRate", r))}, " +
                            $"{Inv(Utility.GetDecimalFromRow("TaxAmount", r))}, {Inv(taxFees[i] * baseSign)}, {Inv(rate)}, GETDATE())");
                    }
                    shared += itemFees.Sum() + taxFees.Sum();
                }
                expected[pid] = shared * baseSign;
            }

            string sql = "delete from SaleReceiptDetailMerchantFeeDetails where SaleReceiptID = @id; " +
                "delete from SaleReceiptDetailTaxMerchantFeeDetails where SaleReceiptID = @id; " +
                "delete from SaleReceiptDetailCustomFeeMerchantFeeDetails where SaleReceiptID = @id; " +
                InsertBatch("SaleReceiptDetailMerchantFeeDetails",
                    "ID, SaleReceiptID, SaleReceiptDetailID, SaleReceiptPaymentDetailID, ItemID, BaseAmount, MerchantFeeForItem, MerchantFeeRate, CreatedDate", itemValues) +
                InsertBatch("SaleReceiptDetailTaxMerchantFeeDetails",
                    "ID, SaleReceiptID, SaleReceiptDetailID, SaleReceiptDetailTaxDetailID, SaleReceiptPaymentDetailID, ItemID, TaxCodeID, TaxRate, BaseAmount, MerchantFeeForTax, MerchantFeeRate, CreatedDate", taxValues) +
                InsertBatch("SaleReceiptDetailCustomFeeMerchantFeeDetails",
                    "ID, SaleReceiptID, SaleReceiptPaymentDetailID, BaseAmount, MerchantFeeForCustomFee, MerchantFeeRate, CreatedDate", customValues);
            ExecuteLogged(cmd, sql, new SqlParameter("@id", saleReceiptID));

            // What was written must share out exactly the fee of each payment.
            DataTable written = LoadRows(cmd, "select SaleReceiptPaymentDetailID pid, sum(fee) fee from (" +
                "select SaleReceiptPaymentDetailID, MerchantFeeForItem fee from SaleReceiptDetailMerchantFeeDetails where SaleReceiptID = @id union all " +
                "select SaleReceiptPaymentDetailID, MerchantFeeForTax from SaleReceiptDetailTaxMerchantFeeDetails where SaleReceiptID = @id union all " +
                "select SaleReceiptPaymentDetailID, MerchantFeeForCustomFee from SaleReceiptDetailCustomFeeMerchantFeeDetails where SaleReceiptID = @id) x " +
                "group by SaleReceiptPaymentDetailID", saleReceiptID);
            foreach (var payment in expected)
            {
                decimal actual = written.Rows.Cast<DataRow>().Where(r => Convert.ToInt64(r["pid"]) == payment.Key).Sum(r => Utility.GetDecimalFromRow("fee", r));
                if (Math.Abs(actual - payment.Value) > 0.005m)
                    gaps.Add($"Merchant fee per item of payment {payment.Key}: {actual:0.00} (expected {payment.Value:0.00})");
            }
            return gaps;
        }

        /// <summary>One payment's budget shared by weight (POS AppendItem/TaxMerchantFeeInserts + ApplyRemainderByRange).</summary>
        private static decimal[] SplitFee(DataTable rows, string weightColumn, decimal total, decimal budget, int baseSign)
        {
            int n = rows.Rows.Count;
            decimal[] fees = new decimal[n];
            if (n == 0 || total <= 0 || budget == 0)
                return fees;

            int[] ranges = new int[n];
            decimal used = 0;
            for (int i = 0; i < n; i++)
            {
                DataRow r = rows.Rows[i];
                fees[i] = PosRoundUp(budget * Utility.GetDecimalFromRow(weightColumn, r) * baseSign / total);
                ranges[i] = r.Table.Columns.Contains("Range") && !r.IsNull("Range") ? Convert.ToInt32(r["Range"]) : int.MinValue;
                used += fees[i];
            }

            decimal remainder = budget - used;
            if (remainder == 0)
                return fees;
            List<int> order = Enumerable.Range(0, n).OrderByDescending(i => fees[i] > 0).ThenByDescending(i => ranges[i]).ToList();
            if (remainder > 0)
            {
                fees[order[0]] += remainder;
                return fees;
            }
            foreach (int i in order)
            {
                if (remainder == 0 || fees[i] <= 0) break;
                decimal take = Math.Min(fees[i], -remainder);
                fees[i] -= take;
                remainder += take;
            }
            if (remainder != 0)
                fees[order[0]] += remainder;
            return fees;
        }

        /// <summary>One tax row of a line kept on the ticket whose tax changes when the ticket's tax is rounded again.</summary>
        private sealed class TaxFix
        {
            public object TaxRowID;
            public object DetailID;
            public string GroupID;
            public decimal Delta;
        }

        /// <summary>One tax row in the rounding, before and after the refund.</summary>
        private sealed class TaxEntry
        {
            public DataRow Row;
            public DataRow Line;
            public decimal SalesBefore, TaxBefore, SalesAfter, TaxAfter;
            public bool Kept;
        }

        private static readonly string[] LineDiscountColumns = { "DiscountAmount", "TotalSaleDiscountAmount", "ItemDiscountValue", "StoreDiscountValue",
            "ItemDiscountByPriceLevelAmount", "MMLeastExpensiveDiscountValue" };

        /// <summary>
        /// The POS works the tax out again for the lines left after a refund (SaleReceipt.CalculateTax): per tax code each line
        /// gets RoundUp(line sales × rate) and the gap to RoundUp(all the sales × rate) goes onto the last line by Range that
        /// has tax. Keeping the old line taxes instead leaves the rounding cent the ticket carried on its lines (e.g. 8.02 of
        /// lines + 0.01 on the last one = 8.03) where it no longer belongs, and the ticket stays a cent off the POS.
        /// Returns the changes to the kept tax rows. Empty when nothing changes, and also (old behaviour kept) when the ticket
        /// is not one this is checked for (no tax rows, discounts, VAT, part of a line with several taxes) or when its saved
        /// taxes did not come out of this formula before the refund.
        /// </summary>
        private List<TaxFix> PlanTaxRerounding(SqlCommand cmd, RefundCheck before, bool hasTaxDetails)
        {
            List<TaxFix> none = new List<TaxFix>();
            DataRow receipt = before.Receipt;
            if (!hasTaxDetails || RowValue(receipt, "TaxAmount") == 0 || RowValue(receipt, "TotalDiscountAmount") != 0)
                return none;

            List<DataRow> active = before.Lines.Rows.Cast<DataRow>().Where(r => Utility.GetIntFromRow("Status", r) != 2).ToList();
            if (active.Any(r => (r.Table.Columns.Contains("TaxType") && Utility.GetIntFromRow("TaxType", r) == 1 && Utility.GetDecimalFromRow("TaxAmount", r) != 0)
                || LineDiscountColumns.Any(c => RowValue(r, c) != 0)))
                return none;

            Dictionary<string, ObjectValues> refunded = new Dictionary<string, ObjectValues>(StringComparer.OrdinalIgnoreCase);
            foreach (ObjectValues value in requestModel.objectValues)
                refunded[value.SaleReceiptDetailID?.ToString() ?? ""] = value;

            DataTable taxRows = LoadRows(cmd, "select SaleReceiptDetailTaxDetailID, SaleReceiptDetailID, TaxCodeID, TaxRate, TaxAmount, Status " +
                "from SaleReceiptDetailTaxDetails where SaleReceiptID = @id", receipt["SaleReceiptID"]);
            Dictionary<string, List<DataRow>> rowsOf = taxRows.Rows.Cast<DataRow>().Where(r => Utility.GetIntFromRow("Status", r) != 2)
                .GroupBy(r => r["SaleReceiptDetailID"].ToString(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            // Tax rows by (code, rate), in the order the POS lists them: lines by Range (an item, then its modifiers).
            Dictionary<string, List<TaxEntry>> byCode = new Dictionary<string, List<TaxEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (DataRow line in active.Where(r => !IsComp(r)).OrderBy(r => Utility.GetDecimalFromRow("Range", r)))
            {
                string id = line["SaleReceiptDetailID"].ToString();
                if (!rowsOf.TryGetValue(id, out List<DataRow> rows))
                    continue;
                decimal sales = Utility.GetDecimalFromRow("ExtendedPrice", line);
                if (rows.Sum(r => Utility.GetDecimalFromRow("TaxAmount", r)) != Utility.GetDecimalFromRow("TaxAmount", line))
                    return none;
                refunded.TryGetValue(id, out ObjectValues item);
                if (item != null && item.IsPartialRefund && rows.Count > 1)
                    return none;

                foreach (DataRow row in rows)
                {
                    decimal rate = Utility.GetDecimalFromRow("TaxRate", row);
                    if (rate <= 0)
                        continue;
                    decimal tax = Utility.GetDecimalFromRow("TaxAmount", row);
                    TaxEntry entry = new TaxEntry { Row = row, Line = line, SalesBefore = sales, TaxBefore = tax, Kept = item == null || item.IsPartialRefund };
                    entry.SalesAfter = item == null ? sales : item.IsPartialRefund ? sales - item.RefundExtendedPrice : 0;
                    entry.TaxAfter = item == null ? tax : item.IsPartialRefund ? tax - item.RefundTaxAmount : 0;
                    string key = Utility.GetStringFromRow("TaxCodeID", row).Trim() + "|" + rate.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture);
                    if (!byCode.TryGetValue(key, out List<TaxEntry> list))
                        byCode[key] = list = new List<TaxEntry>();
                    list.Add(entry);
                }
            }

            List<TaxFix> fixes = new List<TaxFix>();
            foreach (var code in byCode)
            {
                decimal rate = Utility.GetDecimalFromRow("TaxRate", code.Value[0].Row);
                // The saved taxes must be what the formula gives for the ticket as it is now, to the cent.
                decimal[] now = PosLineTaxes(code.Value.Select(e => e.SalesBefore).ToList(), rate);
                for (int i = 0; i < code.Value.Count; i++)
                    if (now[i] != code.Value[i].TaxBefore)
                        return none;

                List<TaxEntry> kept = code.Value.Where(e => e.Kept).ToList();
                decimal[] after = PosLineTaxes(kept.Select(e => e.SalesAfter).ToList(), rate);
                for (int i = 0; i < kept.Count; i++)
                {
                    decimal delta = after[i] - kept[i].TaxAfter;
                    if (delta != 0)
                        fixes.Add(new TaxFix { TaxRowID = kept[i].Row["SaleReceiptDetailTaxDetailID"], DetailID = kept[i].Line["SaleReceiptDetailID"],
                            GroupID = Utility.GetStringFromRow("GroupID", kept[i].Line), Delta = delta });
                }
            }
            // Only rounding cents move here; anything bigger means a setup this was not checked against.
            return Math.Abs(fixes.Sum(f => f.Delta)) <= 0.01m * Math.Max(1, fixes.Count) ? fixes : none;
        }

        /// <summary>SaleReceipt.CalculateTax for one tax code: each line RoundUp(sales × rate), the gap to the ticket's tax on the last line with tax.</summary>
        private static decimal[] PosLineTaxes(List<decimal> sales, decimal rate)
        {
            decimal[] tax = sales.Select(s => PosRoundUp(s * rate / 100)).ToArray();
            decimal gap = PosRoundUp(sales.Sum() * rate / 100) - tax.Sum();
            if (gap != 0)
            {
                int last = Array.FindLastIndex(tax, t => t != 0);
                if (last < 0)
                    last = sales.FindLastIndex(s => s != 0);
                if (last >= 0)
                    tax[last] += gap;
            }
            return tax;
        }

        /// <summary>Writes the re-rounded tax onto the kept tax rows, their lines and the Final* totals of their item group (on the item row).</summary>
        private static void ApplyTaxRerounding(SqlCommand cmd, object saleReceiptID, DataTable lines, List<TaxFix> fixes)
        {
            bool finals = lines.Columns.Contains("FinalTaxAmount") && lines.Columns.Contains("FinalNetSalesTax");
            foreach (TaxFix fix in fixes)
            {
                ExecuteLogged(cmd, "update SaleReceiptDetailTaxDetails set TaxAmount = TaxAmount + @d where SaleReceiptID = @sid and SaleReceiptDetailTaxDetailID = @id",
                    new SqlParameter("@d", fix.Delta), new SqlParameter("@sid", saleReceiptID), new SqlParameter("@id", fix.TaxRowID));
                ExecuteLogged(cmd, "update SaleReceiptDetails set TaxAmount = TaxAmount + @d where SaleReceiptDetailID = @id",
                    new SqlParameter("@d", fix.Delta), new SqlParameter("@id", fix.DetailID));
                // UpdateFinalSaleReceipt: FinalTotalSales (price + tax - discounts) carries the tax too.
                if (finals)
                    ExecuteLogged(cmd, "update SaleReceiptDetails set FinalTaxAmount = FinalTaxAmount + @d, FinalNetSalesTax = FinalNetSalesTax + @d" +
                        (lines.Columns.Contains("FinalTotalSales") ? ", FinalTotalSales = FinalTotalSales + @d " : " ") +
                        "where SaleReceiptID = @sid and GroupID = @g and Status <> 2 and (ISNULL(PriceInitial, '') = '' or PriceInitial = 'P' collate Latin1_General_CS_AS)",
                        new SqlParameter("@d", (double)fix.Delta), new SqlParameter("@sid", saleReceiptID), new SqlParameter("@g", fix.GroupID));
            }
        }

        /// <summary>
        /// SaleReceipt_New.CalculateCashDiscountPerItem, run by the POS refund when the ticket's cash discount percent is not its
        /// SVC fee percent and cash discount was paid: the cash discount paid is shared over the lines kept, a rounded unit per
        /// dollar, the gap put on the lines from the bottom up. Lines it skips keep what they have. Returns the lines changed.
        /// </summary>
        private static int ApplyCashDiscountPerItem(SqlCommand cmd, object saleReceiptID, decimal cashDiscountPaid, decimal total)
        {
            DataTable lines = LoadRows(cmd, "select SaleReceiptDetailID, ISNULL(ExtendedPrice, 0) ExtendedPrice, ISNULL(CashDiscountPerItem, 0) CashDiscountPerItem, " +
                "ISNULL(IsCompItem, 0) IsCompItem from SaleReceiptDetails where SaleReceiptID = @id and Status <> 2 order by [Range]", saleReceiptID);
            List<DataRow> rows = lines.Rows.Cast<DataRow>().ToList();
            decimal[] cd = rows.Select(r => Utility.GetDecimalFromRow("CashDiscountPerItem", r)).ToArray();
            Func<int, decimal> ext = i => Utility.GetDecimalFromRow("ExtendedPrice", rows[i]);
            Func<int, bool> skip = i => Convert.ToBoolean(rows[i]["IsCompItem"]) || ext(i) <= 0;

            decimal unit = total > 0 ? PosRoundUp(cashDiscountPaid / total) : 0;
            decimal shared = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (skip(i)) continue;
                cd[i] = PosRoundUp(unit * ext(i));
                shared += cd[i];
            }

            decimal remaining = cashDiscountPaid - shared;
            bool open = true;
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                if (remaining == 0) open = false;
                if (skip(i) || ext(i) - cd[i] <= 0 || !open) continue;
                if (i == 0)
                    cd[i] += remaining;
                else if (ext(i) - cd[i] >= remaining)
                {
                    decimal moved = cd[i] + remaining;
                    if (moved < 0) { cd[i] = 0; remaining = moved; }
                    else { cd[i] = moved; remaining = 0; open = false; }
                }
                else
                {
                    decimal room = ext(i) - cd[i];
                    cd[i] += room;
                    remaining -= room;
                }
            }

            int changed = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (cd[i] == Utility.GetDecimalFromRow("CashDiscountPerItem", rows[i])) continue;
                ExecuteLogged(cmd, "update SaleReceiptDetails set CashDiscountPerItem = @cd where SaleReceiptDetailID = @id",
                    new SqlParameter("@cd", cd[i]), new SqlParameter("@id", rows[i]["SaleReceiptDetailID"]));
                changed++;
            }
            return changed;
        }

        /// <summary>
        /// SaleReceiptHelperABS.UpdateFinalSaleReceipt, which the POS runs after every refund: the Final* report columns of the
        /// ticket's lines, summed again over each item group still on the ticket. False (nothing run) on a database missing
        /// a column it reads.
        /// </summary>
        private static bool RunPosFinalTotals(SqlCommand cmd, object saleReceiptID)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = "select (select count(*) from sys.columns where object_id = object_id('SaleReceiptDetails') and name in " +
                "('FinalQuantity','FinalDiscountAmount','FinalCashDiscount','FinalCoinDiscount','FinalTaxAmount','FinalTotalSales','FinalGrossSales','FinalNetSales'," +
                "'FinalNetSalesTax','CashDiscountPerItem','CoinDiscountPerItem','ItemDiscountValue','TotalSaleDiscountAmount','StoreDiscountValue','DiscountAmount'," +
                "'TotalSaleDiscountAmountByCustomer','ItemDiscountByPriceLevelAmount','IsCompItem','PriceInitial','GroupID')) " +
                "+ (select count(*) from sys.columns where object_id = object_id('Departments') and name in ('Level','DepartmentID','DepartmentName')) " +
                "+ (select count(*) from sys.columns where object_id = object_id('Items') and name = 'DeptDeptID')";
            if (Convert.ToInt32(cmd.ExecuteScalar()) != 24)
                return false;

            ExecuteLogged(cmd, @"WITH FinalSaleReceiptDetails AS (
    SELECT d.DepartmentID AS ID, d.DepartmentName AS Name, sdi.SaleReceiptDetailID,
        SUM(v.Quantity) AS FinalQuantity, SUM(v.DiscountAmount) AS FinalDiscountAmount, SUM(v.CashDiscount) AS FinalCashDiscountAmount,
        SUM(v.CoinDiscount) AS FinalCoinDiscountAmount, SUM(v.TaxAmount) AS FinalTaxAmount, SUM(v.TotalSales) AS FinalTotalSales,
        SUM(v.GrossSales) AS FinalGrossSales, SUM(v.NetSales) AS FinalNetSales, SUM(v.NetSalesTax) AS FinalNetSalesTax
    FROM SaleReceiptDetails sdi
        JOIN SaleReceipts s ON sdi.SaleReceiptID = s.SaleReceiptID
        JOIN SaleReceiptDetails sda ON sdi.SaleReceiptID = sda.SaleReceiptID AND sda.GroupID = sdi.GroupID AND sda.Status NOT IN (2, 98) AND sda.IsCompItem = 0
        JOIN Items i ON sdi.ItemID = i.ItemID
        RIGHT JOIN Departments d ON i.DeptDeptID = d.DepartmentID AND d.DepartmentID != -4 AND d.[Level] = 1
    OUTER APPLY (
        SELECT CASE WHEN (sda.PriceInitial IS NULL OR sda.PriceInitial = 'P') THEN sdi.Quantity ELSE 0 END AS Quantity,
            (sda.ItemDiscountValue + sda.TotalSaleDiscountAmount + sda.StoreDiscountValue + sda.DiscountAmount + sda.TotalSaleDiscountAmountByCustomer
             + sda.ItemDiscountByPriceLevelAmount) AS DiscountAmount,
            sda.CashDiscountPerItem AS CashDiscount,
            sda.CoinDiscountPerItem AS CoinDiscount,
            sda.TaxAmount AS TaxAmount,
            (sda.ExtendedPrice + sda.TaxAmount - sda.CashDiscountPerItem - sda.CoinDiscountPerItem) AS TotalSales,
            (sda.ExtendedPrice + sda.ItemDiscountValue + sda.TotalSaleDiscountAmount + sda.StoreDiscountValue + sda.DiscountAmount
             + sda.TotalSaleDiscountAmountByCustomer + sda.ItemDiscountByPriceLevelAmount) AS GrossSales,
            (sda.ExtendedPrice - CASE WHEN (s.CashDiscountAmount > s.SVCFeeAmount) THEN sda.CashDiscountPerItem ELSE 0 END - sda.CoinDiscountPerItem) AS NetSales,
            (sda.TaxAmount + sda.ExtendedPrice - CASE WHEN (s.CashDiscountAmount > s.SVCFeeAmount) THEN sda.CashDiscountPerItem ELSE 0 END - sda.CoinDiscountPerItem) AS NetSalesTax
    ) v
    WHERE s.SaleReceiptID = @id
    GROUP BY d.DepartmentID, d.DepartmentName, sdi.SaleReceiptDetailID)
UPDATE srd SET
    srd.finalQuantity = fsd.FinalQuantity, srd.finalDiscountAmount = fsd.FinalDiscountAmount, srd.finalCashDiscount = fsd.FinalCashDiscountAmount,
    srd.finalCoinDiscount = fsd.FinalCoinDiscountAmount, srd.finalTaxAmount = fsd.FinalTaxAmount, srd.finalTotalSales = fsd.FinalTotalSales,
    srd.finalGrossSales = fsd.FinalGrossSales, srd.finalNetSales = fsd.FinalNetSales, srd.finalNetSalesTax = fsd.FinalNetSalesTax
FROM dbo.SaleReceiptDetails srd
INNER JOIN FinalSaleReceiptDetails fsd ON srd.SaleReceiptDetailID = fsd.SaleReceiptDetailID", new SqlParameter("@id", saleReceiptID));
            return true;
        }

        /// <summary>Utility.RoundUp of the POS: 2 decimals, a half cent or more goes up (away from zero).</summary>
        private static decimal PosRoundUp(decimal value)
        {
            decimal size = Math.Abs(value);
            decimal rounded = Math.Round(size, 2);
            if (rounded < size && size - rounded >= 0.005m)
                rounded += 0.01m;
            return value < 0 ? -rounded : rounded;
        }

        private static string Inv(decimal d) => d.ToString(System.Globalization.CultureInfo.InvariantCulture);

        private static string GuidOrNull(object value) => value == null || value == DBNull.Value || string.IsNullOrEmpty(value.ToString()) ? "NULL" : "'" + value + "'";

        private static string InsertBatch(string table, string columns, List<string> rows)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < rows.Count; i += 500)
                sb.Append($"insert into {table} ({columns}) values ").Append(string.Join(",", rows.Skip(i).Take(500))).Append("; ");
            return sb.ToString();
        }

        /// <summary>Ticket service charges the POS recalculates on a refund (amounts and their tax).</summary>
        private static readonly string[] ServiceChargeColumns = { "ServiceFee", "ServiceFeeTaxAmount", "ServiceChargeTaxAmount",
            "PartyServiceFeeAmount", "PartyServiceFeeTaxAmount", "AreaFeeAmount", "AreaFeeTaxAmount",
            "AutoGratuityAmount", "AutoGratuityTaxAmount", "ExtraFeeAmount", "ExtraFeeTaxAmount", "SalesOrderFee" };

        /// <summary>A column that older databases may not have (0 when missing or NULL).</summary>
        private static decimal RowValue(DataRow row, string column)
        {
            return row != null && row.Table.Columns.Contains(column) ? Utility.GetDecimalFromRow(column, row) : 0;
        }

        /// <summary>
        /// The POS SVC fee / cash discount formula, for the one setup it was checked against on real POS refunds:
        /// percent type (CreditCardConfigValue.SVCFeeType = 1), tax not included in the fee, no surcharge, no dual price.
        /// Same steps and rounding as Utility.CalculateSVCFeeAmount / CalculateCashDiscountAmount called from
        /// SaleWorkItem.UpdateTotalSale with one payment. All zero when the ticket had neither (Utility.IsCredit false).
        /// </summary>
        private sealed class CardFeeRules
        {
            public decimal SvcPercent, CashPercent, TaxRate;
            public bool ApplyTax;

            /// <summary>{ SVC fee incl. its tax, its tax, cash discount incl. its tax, its tax } for a ticket total and tax.</summary>
            public decimal[] For(decimal total, decimal tax)
            {
                if (total <= 0)
                    return new decimal[4];
                if (!ApplyTax)
                    return new[] { PosRoundUp(total * (SvcPercent / 100)), 0m, PosRoundUp(total * (CashPercent / 100)), 0m };
                if (total < tax)
                    return new decimal[4];

                // Utility.RemoveTaxForSVCFee: no fee tax when the ticket has no tax (VAT tickets never get here).
                bool removeTax = tax == 0;
                decimal net = total - tax;
                decimal svc = PosRoundUp(net * (SvcPercent / 100));
                decimal svcTax = svc <= 0 || removeTax ? 0 : PosRoundUp(TaxRate * svc / 100);
                decimal svcTotal = svc + svcTax;
                decimal cd = PosRoundUp(net * (CashPercent / 100));
                decimal cdTax = cd <= 0 || removeTax || svcTotal == 0 ? 0 : PosRoundUp(TaxRate * cd / 100);
                return new[] { svcTotal, svcTax, cd + cdTax, cdTax };
            }
        }

        /// <summary>Service charges of a ticket and their tax, as MasterSaleReceipt.CalculateAmountWithFee leaves them.</summary>
        private sealed class ServiceCharges
        {
            public decimal Party, PartyTax, Area, AreaTax, Service, ServiceTax, Auto, AutoTax, Total, Tax;
            public string TaxCodeID = "0";
            public decimal TaxRate;
            /// <summary>One row per service charge tax (SaleReceiptServiceChargeTaxDetails).</summary>
            public List<ServiceChargeTaxRow> Rows = new List<ServiceChargeTaxRow>();
        }

        private sealed class ServiceChargeTaxRow
        {
            public string Code;
            public decimal Rate, ServiceTax, PartyTax, AreaTax, AutoTax;
        }

        /// <summary>
        /// Party service fee, area fee, manual service charge and auto gratuity of the POS (MasterSaleReceipt.CalculateExtraCharge,
        /// CalculateAmountWithFee, CalculateAutoGratuity, CalculateMultiTax_ServiceChargeTax) for a ticket without discount, VAT,
        /// extra fee, order fee or delivery fee.
        /// </summary>
        private sealed class ServiceChargeRules
        {
            public bool AddItemTax, PartyOn, AreaOn, ManualOn, AutoOn, RemoveTax;
            public decimal PartyPercent, AreaPercent, ServicePercent, ServiceFixed, AutoPercent;
            /// <summary>Service charge tax codes (ChargeTypeTaxes, charge type 1) in SortOrder: code, rate. Null = no tax table.</summary>
            public List<KeyValuePair<string, decimal>> TaxRows;

            /// <param name="subtotal">Σ RoundUp(Price × Quantity) of the lines (no comp lines).</param>
            /// <param name="itemsTax">Tax of the lines.</param>
            public ServiceCharges For(decimal subtotal, decimal itemsTax)
            {
                ServiceCharges c = new ServiceCharges();
                decimal b = subtotal + (AddItemTax ? itemsTax : 0);
                if (PartyOn) c.Party = PosRoundUp(PartyPercent * b / 100);
                if (AreaOn) c.Area = PosRoundUp(AreaPercent * b / 100);
                if (ManualOn) c.Service = ServicePercent != 0 ? PosRoundUp(b * ServicePercent / 100) : PosRoundUp(ServiceFixed);
                // Auto gratuity on the subtotal plus all the fees before it.
                if (AutoOn && AutoPercent > 0) c.Auto = PosRoundUp(AutoPercent * (b + c.Party + c.Area + c.Service) / 100);
                c.Total = PosRoundUp(c.Party + c.Area + c.Service + c.Auto);

                // Utility.RemoveTax / RemoveTaxForSVCFee (no item tax), no tax table, or nothing to tax: no service charge tax.
                if (RemoveTax || itemsTax == 0 || TaxRows == null || c.Total == 0)
                    return c;

                decimal rateSum = 0;
                foreach (var row in TaxRows)
                {
                    rateSum += row.Value;
                    if (row.Key == "0")
                        continue;
                    decimal total = PosRoundUp(c.Total * row.Value / 100);
                    decimal p = PosRoundUp(c.Party * row.Value / 100), a = PosRoundUp(c.Area * row.Value / 100),
                        s = PosRoundUp(c.Service * row.Value / 100), g = PosRoundUp(c.Auto * row.Value / 100);
                    decimal diff = total - (p + a + s + g);
                    // DistributeRoundingDifference, then DistributeRoundingDifference_Amount, in the POS order
                    // (party, area, service, extra fee, auto gratuity, order fee).
                    if (diff != 0)
                    {
                        if (p != 0) p += diff;
                        else if (a != 0) a += diff;
                        else if (s != 0) s += diff;
                        else if (g != 0) g += diff;
                        else if (c.Party != 0) p += diff;
                        else if (c.Area != 0) a += diff;
                        else if (c.Service != 0) s += diff;
                        else if (c.Auto != 0) g += diff;
                    }
                    c.PartyTax += p;
                    c.AreaTax += a;
                    c.ServiceTax += s;
                    c.AutoTax += g;
                    c.Tax += total;
                    c.Rows.Add(new ServiceChargeTaxRow { Code = row.Key, Rate = row.Value, ServiceTax = s, PartyTax = p, AreaTax = a, AutoTax = g });
                }
                int min = TaxRows.Count == 0 ? 0 : TaxRows.Min(r => int.TryParse(r.Key, out int code) ? code : 0);
                c.TaxCodeID = min.ToString();
                c.TaxRate = rateSum;
                return c;
            }
        }

        /// <summary>What the POS refund writes on a one-payment ticket with an SVC fee, a cash discount or a service charge.</summary>
        private sealed class RefundFeePlan
        {
            public CardFeeRules Rules;
            public bool IsCash, IsCard, HasCardFees, HasCharges;
            /// <summary>Card refund without the SVC fee: the SVC fee / cash discount columns stay as saved (Svc*New = saved).</summary>
            public bool KeepSvcFee;
            /// <summary>SVC fee / cash discount kept by an earlier refund: they stay on top of the formula (0 otherwise).</summary>
            public decimal KeptSvc, KeptCd;
            public DataRow Receipt, Payment;
            public decimal TotalOld, TaxOld, TotalNew, TaxNew;
            public decimal SvcOld, CdOld, SvcNew, SvcTaxNew, CdNew, CdTaxNew;
            public ServiceCharges Charges;
            public bool ServerApplyTax;
            /// <summary>The card ticket was saved with no cash discount tax: it stays 0.</summary>
            public bool KeepCdTaxZero;
            public Dictionary<string, decimal> PaymentCharges;
            /// <summary>Paid with several payments: what the other payments carry, left as it is.</summary>
            public bool Multi;
            /// <summary>The cash discount paid is shared over the lines again (cash, percents differing).</summary>
            public bool CdPerItem;
            public decimal OtherSvc, OtherSvcTax, OtherCd, OtherCdTax, OtherTaxByPayment;
            /// <summary>Another payment of the ticket holding its service charges, and their new values there (else null).</summary>
            public DataRow ChargeHolder;
            public Dictionary<string, decimal> HolderCharges;

            public decimal TicketDrop => TotalOld - TotalNew;
            public decimal TaxDrop => TaxOld - TaxNew;
            /// <summary>The chosen payment's SVC fee before and after: the ticket's less what the other payments carry.</summary>
            public decimal PaySvcOld => SvcOld - OtherSvc;
            public decimal PaySvcNew => SvcNew - OtherSvc;
            public decimal PaySvcTaxNew => SvcTaxNew - OtherSvcTax;
            /// <summary>A cash-like payment gets its SVC fee back as cash discount (one payment: the ticket's cash discount).</summary>
            public decimal PayCdNew => Multi ? PaySvcNew : CdNew;
            public decimal PayCdTaxNew => Multi ? PaySvcTaxNew : CdTaxNew;

            /// <summary>SaleReceipts columns, as SaleWorkItem.CalculateRefundMasterSaleReceipt + UpdateTicketRefundFinished leave them.</summary>
            public Dictionary<string, decimal> HeaderValues()
            {
                bool cashPaid = IsCash && CdNew > 0;
                Dictionary<string, decimal> values = new Dictionary<string, decimal>();
                if (HasCardFees && !KeepSvcFee)
                {
                    values["SVCFeeAmount"] = SvcNew;
                    values["SVCFeeTaxAmount"] = SvcTaxNew;
                    values["SVCFeePaidAmount"] = SvcNew;
                    values["SVCFeeTaxPaidAmount"] = SvcTaxNew;
                    values["CashDiscountAmount"] = CdNew;
                    values["CashDiscountTaxAmount"] = KeepCdTaxZero ? 0 : CdTaxNew;
                    values["CashDiscountPaidAmount"] = Multi ? OtherCd + (IsCash ? PayCdNew : 0) : cashPaid ? CdNew : 0;
                    values["CashDiscountTaxPaidAmount"] = Multi ? OtherCdTax + (IsCash ? PayCdTaxNew : 0) : cashPaid ? CdTaxNew : 0;
                }
                if (HasCharges)
                {
                    values["PartyServiceFeeAmount"] = Charges.Party;
                    values["PartyServiceFeeTaxAmount"] = Charges.PartyTax;
                    values["AreaFeeAmount"] = Charges.Area;
                    values["AreaFeeTaxAmount"] = Charges.AreaTax;
                    values["ServiceFee"] = Charges.Service;
                    values["ServiceFeeTaxAmount"] = Charges.ServiceTax;
                    values["AutoGratuityAmount"] = Charges.Auto;
                    values["AutoGratuityTaxAmount"] = Charges.AutoTax;
                    values["ServiceChargeTaxAmount"] = Charges.Tax;
                    values["ServiceChargeTaxRate"] = Charges.TaxRate;
                    values["SalesOrderFee"] = Charges.Total;
                }
                return values.Where(v => Receipt.Table.Columns.Contains(v.Key)).ToDictionary(v => v.Key, v => v.Value);
            }

            /// <summary>Payment columns, as RedistributeRefundPaymentsForOnlyMethod + ReUpdateServiceCharge leave them.</summary>
            public Dictionary<string, decimal> PaymentValues()
            {
                Dictionary<string, decimal> values = new Dictionary<string, decimal>(PaymentCharges)
                {
                    ["SVCFeeAmount"] = PaySvcNew,
                    ["SVCFeeTaxAmount"] = PaySvcTaxNew,
                    ["CashDiscountAmount"] = IsCash ? PayCdNew : 0,
                    ["CashDiscountTaxAmount"] = IsCash ? PayCdTaxNew : 0,
                    ["TaxAmountByPaymentModeTaxCustomFee"] = ServerApplyTax ? TaxNew - OtherTaxByPayment : 0,
                    ["IsCalculateTaxCustomFee"] = ServerApplyTax && PaySvcTaxNew != 0 ? 1 : 0,
                };
                // A cash payment carries no card fee after the POS refund.
                if (IsCash && RowValue(Payment, "MerchantFee") != 0)
                    values["MerchantFee"] = 0;
                // SVC fee kept: the payment's SVC fee, cash discount and the tax the fee tax was worked on stay as saved.
                if (KeepSvcFee)
                    foreach (string column in new[] { "SVCFeeAmount", "SVCFeeTaxAmount", "CashDiscountAmount", "CashDiscountTaxAmount",
                        "TaxAmountByPaymentModeTaxCustomFee", "IsCalculateTaxCustomFee" })
                        values.Remove(column);
                return values.Where(v => Payment.Table.Columns.Contains(v.Key)).ToDictionary(v => v.Key, v => v.Value);
            }
        }

        /// <summary>Payment columns that only a service charge fills.</summary>
        private static readonly string[] PaymentServiceChargeColumns = { "PaidServiceFee", "ServiceFee", "ServiceFeeTaxAmount",
            "AreaFeeAmount", "AreaFeeTaxAmount", "PartyServiceFeeAmount", "PartyServiceFeeTaxAmount", "AutoGratuityAmount", "AutoGratuityTaxAmount",
            "OrderFeeAmount", "OrderFeeTaxAmount", "SVCFeeForServiceCharge", "SVCFeeForServiceFee", "SVCFeeForPartyServiceFeeAmount",
            "SVCFeeForAreaFeeAmount", "SVCFeeForAutoGratuityAmount", "SVCFeeForOrderFeeAmount", "MerchantFeeForServiceFee",
            "MerchantFeeForAreaFeeAmount", "MerchantFeeForPartyServiceFeeAmount", "MerchantFeeForAutoGratuityAmount", "MerchantFeeForOrderFeeAmount",
            "MerchantFeeForServiceFeeTaxAmount", "MerchantFeeForAreaFeeTaxAmount", "MerchantFeeForPartyServiceFeeTaxAmount",
            "MerchantFeeForAutoGratuityTaxAmount", "MerchantFeeForOrderFeeTaxAmount" };

        /// <summary>
        /// The service charge columns of the payment, as SaleReceipt_New.ReUpdateServiceCharge writes them from the ticket
        /// (only party / area / manual service charges here). SVCFeeFor* and MerchantFeeFor* only for a card.
        /// </summary>
        private static Dictionary<string, decimal> PaymentServiceCharges(ServiceCharges c, bool isCard, bool applyTax, decimal svcPercent, bool svcIsPercent,
            decimal merchantPercent, decimal storeMerchantPercent)
        {
            // Configuration.CalculateSVCFee (no surcharge, tax not included in the fee).
            Func<decimal, bool, decimal> svcFee = (amount, apply) =>
                amount == 0 || !svcIsPercent ? 0 : apply ? PosRoundUp(amount * (svcPercent / 100)) : Math.Round(amount * (svcPercent / 100), 2);
            // Configuration.CalculateMerchantFee(session, amount, percent).
            Func<decimal, decimal> merchantFee = amount =>
                merchantPercent <= 0 ? Math.Round(amount * (storeMerchantPercent / 100), 2) : amount <= 0 ? 0 : Math.Round(amount * (merchantPercent / 100), 2);

            decimal service = c.Service + c.ServiceTax, area = c.Area + c.AreaTax, party = c.Party + c.PartyTax, auto = c.Auto + c.AutoTax;
            decimal paid = service + area + party + auto;
            Dictionary<string, decimal> v = new Dictionary<string, decimal>
            {
                ["ServiceFee"] = service,
                ["AreaFeeAmount"] = area,
                ["PartyServiceFeeAmount"] = party,
                ["AutoGratuityAmount"] = auto,
                ["OrderFeeAmount"] = 0,
                ["PaidServiceFee"] = paid,
                ["ServiceFeeTaxAmount"] = c.ServiceTax,
                ["AreaFeeTaxAmount"] = c.AreaTax,
                ["PartyServiceFeeTaxAmount"] = c.PartyTax,
                ["AutoGratuityTaxAmount"] = c.AutoTax,
                ["OrderFeeTaxAmount"] = 0,
            };
            foreach (string column in new[] { "SVCFeeForServiceCharge", "SVCFeeForServiceFee", "SVCFeeForPartyServiceFeeAmount", "SVCFeeForAreaFeeAmount",
                "SVCFeeForAutoGratuityAmount", "SVCFeeForOrderFeeAmount", "MerchantFeeForServiceFee", "MerchantFeeForAreaFeeAmount",
                "MerchantFeeForPartyServiceFeeAmount", "MerchantFeeForAutoGratuityAmount", "MerchantFeeForOrderFeeAmount",
                "MerchantFeeForServiceFeeTaxAmount", "MerchantFeeForAreaFeeTaxAmount", "MerchantFeeForPartyServiceFeeTaxAmount",
                "MerchantFeeForAutoGratuityTaxAmount", "MerchantFeeForOrderFeeTaxAmount" })
                v[column] = 0;
            if (!isCard)
                return v;

            if (applyTax)
            {
                decimal taxes = c.ServiceTax + c.PartyTax + c.AreaTax + c.AutoTax;
                v["SVCFeeForServiceCharge"] = svcFee(paid - taxes, true);
                v["SVCFeeForServiceFee"] = svcFee(service - c.ServiceTax, true);
                v["SVCFeeForPartyServiceFeeAmount"] = svcFee(party - c.PartyTax, true);
                v["SVCFeeForAreaFeeAmount"] = svcFee(area - c.AreaTax, true);
                v["SVCFeeForAutoGratuityAmount"] = svcFee(auto - c.AutoTax, true);
                v["MerchantFeeForServiceFee"] = merchantFee(service - c.ServiceTax + v["SVCFeeForServiceFee"]);
                v["MerchantFeeForAreaFeeAmount"] = merchantFee(area - c.AreaTax + v["SVCFeeForAreaFeeAmount"]);
                v["MerchantFeeForPartyServiceFeeAmount"] = merchantFee(party - c.PartyTax + v["SVCFeeForPartyServiceFeeAmount"]);
                v["MerchantFeeForAutoGratuityAmount"] = merchantFee(auto - c.AutoTax + v["SVCFeeForAutoGratuityAmount"]);

                // CalculateMerchantFeeForServiceChargeTax: each tax on its own, the rounding gap on one of them.
                decimal onAll = merchantFee(taxes);
                decimal st = merchantFee(c.ServiceTax), at = merchantFee(c.AreaTax), pt = merchantFee(c.PartyTax), gt = merchantFee(c.AutoTax);
                decimal gap = st + at + pt + gt - onAll;
                if (gap != 0)
                {
                    if (pt > 0) pt -= gap;
                    else if (at > 0) at -= gap;
                    else if (st > 0) st -= gap;
                    else if (gt > 0) gt -= gap;
                }
                v["MerchantFeeForServiceFeeTaxAmount"] = st;
                v["MerchantFeeForAreaFeeTaxAmount"] = at;
                v["MerchantFeeForPartyServiceFeeTaxAmount"] = pt;
                v["MerchantFeeForAutoGratuityTaxAmount"] = gt;
            }
            else
            {
                v["SVCFeeForServiceCharge"] = svcFee(paid, false);
                v["SVCFeeForServiceFee"] = svcFee(service, false);
                v["SVCFeeForPartyServiceFeeAmount"] = svcFee(party, false);
                v["SVCFeeForAreaFeeAmount"] = svcFee(area, false);
                v["SVCFeeForAutoGratuityAmount"] = svcFee(auto, false);
                v["MerchantFeeForServiceFee"] = merchantFee(service + v["SVCFeeForServiceFee"]);
                v["MerchantFeeForAreaFeeAmount"] = merchantFee(area + v["SVCFeeForAreaFeeAmount"]);
                v["MerchantFeeForPartyServiceFeeAmount"] = merchantFee(party + v["SVCFeeForPartyServiceFeeAmount"]);
                v["MerchantFeeForAutoGratuityAmount"] = merchantFee(auto + v["SVCFeeForAutoGratuityAmount"]);
            }
            return v;
        }

        /// <summary>Lines of the ticket as they stand after the refund: (line, quantity left) for every line not refunded already.</summary>
        private IEnumerable<Tuple<DataRow, decimal>> LinesAfterRefund(RefundCheck before)
        {
            foreach (DataRow line in before.Lines.Rows)
            {
                if (Utility.GetIntFromRow("Status", line) == 2)
                    continue;
                decimal quantity = (decimal)Convert.ToDouble(line["Quantity"] == DBNull.Value ? 0 : line["Quantity"]);
                ObjectValues item = requestModel.objectValues.FirstOrDefault(o => string.Equals(o.SaleReceiptDetailID?.ToString(), line["SaleReceiptDetailID"].ToString(), StringComparison.OrdinalIgnoreCase));
                if (item != null)
                    quantity = item.IsPartialRefund ? quantity - item.RefundQuantity : 0;
                if (quantity != 0)
                    yield return Tuple.Create(line, quantity);
            }
        }

        /// <summary>CalculateTotalExtPrice_NoDiscount_NoPayOut: Σ RoundUp(Price × Quantity) of the lines that are not comp.</summary>
        private static decimal ChargeBase(IEnumerable<Tuple<DataRow, decimal>> lines)
        {
            decimal sum = 0;
            foreach (var l in lines)
            {
                DataRow r = l.Item1;
                if (r.Table.Columns.Contains("IsCompItem") && r["IsCompItem"] != DBNull.Value && Convert.ToBoolean(r["IsCompItem"]))
                    continue;
                sum += PosRoundUp(Utility.GetDecimalFromRow("Price", r) * l.Item2);
            }
            return sum;
        }

        /// <summary>
        /// SVC fee, cash discount and service charges after the refund, the way the POS refund screen and server work them out
        /// (SaleWorkItem.OnShowFormItemsViewRefundTicketFinish → CalculateRefundMasterSaleReceipt / UpdateTotalSale,
        /// SaleReceipt_New.RedistributeRefundPaymentsForOnlyMethod → ReUpdateServiceCharge). Null when the ticket has none of them.
        /// To be exact or stop, it only goes on when:
        ///  - the ticket has one payment, cash or a card in the Merchant database;
        ///  - the store setup is one the formulas were checked against (see the stops below);
        ///  - the ticket's fee percents are the store's (the POS refuses the refund otherwise too);
        ///  - the formulas give back, to the cent, everything saved on the ticket, its payment and its service charge tax rows
        ///    before the refund.
        /// </summary>
        private RefundFeePlan PlanRefundFees(SqlCommand cmd, RefundCheck before, decimal refundTotal, decimal refundTax)
        {
            DataRow receipt = before.Receipt, payment = before.Payment;
            string[] feeColumns = { "SVCFeeAmount", "SVCFeeTaxAmount", "CashDiscountAmount", "CashDiscountTaxAmount" };
            bool hasCardFees = feeColumns.Any(c => RowValue(receipt, c) != 0 || RowValue(payment, c) != 0);
            bool hasCharges = ServiceChargeColumns.Any(c => RowValue(receipt, c) != 0) || PaymentServiceChargeColumns.Any(c => RowValue(payment, c) != 0);
            if (!hasCardFees && !hasCharges)
                return null;

            const string manual = " Refunding it needs a manual fix - contact TruongDS.";
            string what = hasCharges ? "a service charge" : "an SVC fee / cash discount";
            foreach (string column in new[] { "SVCFeeAmount", "SVCFeePercent", "SVCFeePaidAmount", "CashDiscountAmount", "CashDiscountPercent", "CashDiscountPaidAmount", "PaidAmount" })
                if (hasCardFees && !receipt.Table.Columns.Contains(column))
                    throw new RefundStop($"This ticket has an SVC fee / cash discount but the database has no SaleReceipts.{column}." + manual);

            // The ticket's other payments. Like the POS refund on a selected payment (RedistributeRefundPaymentsForSelectedPayment),
            // they keep their amounts and fees; the chosen one takes the ticket's new fees less what the others carry.
            string paymentID = Utility.GetStringFromRow("SaleReceiptPaymentDetailID", payment);
            List<DataRow> others = LoadRows(cmd, "select * from SaleReceiptPaymentDetails where SaleReceiptID = @id", receipt["SaleReceiptID"]).Rows.Cast<DataRow>()
                .Where(r => Utility.GetStringFromRow("SaleReceiptPaymentDetailID", r) != paymentID).ToList();
            bool multi = others.Count > 0;
            Func<string, decimal> otherSum = column => others.Sum(r => RowValue(r, column));
            // Service charges sit on one payment, the one that paid them (PaidServiceFee): UpdateServiceCharge writes the
            // ticket's new ones there and leaves the other payments' at 0. With one payment, that payment.
            DataRow chargeHolder = payment;
            if (multi)
            {
                List<DataRow> holders = others.Where(r => RowValue(r, "PaidServiceFee") != 0).ToList();
                if (RowValue(payment, "PaidServiceFee") != 0)
                    holders.Insert(0, payment);
                if (hasCharges && holders.Count > 1)
                    throw new RefundStop("The service charge of this ticket is on more than one payment." + manual);
                chargeHolder = holders.FirstOrDefault();
            }
            hasCharges = hasCharges || (chargeHolder != null && PaymentServiceChargeColumns.Any(c => RowValue(chargeHolder, c) != 0));

            // Card refund without the SVC fee (only price and tax go back): the ticket's SVC fee / cash discount stay as saved.
            // Not with service charges: the SVC fee carries a share worked on them (SVCFeeFor*), which follow the items.
            bool keepSvc = requestModel != null && requestModel.KeepSvcFee && before.IsCard && hasCardFees;
            if (keepSvc && hasCharges)
                throw new RefundStop("This ticket has a service charge: its SVC fee follows the service charge, so it cannot be kept. Tick \"Also refund the SVC fee\".");

            int method = Utility.GetIntFromRow("PaymentMethodID", payment);
            // The POS refund (RedistributeRefundPaymentsFor*) treats every method but Credit whose CashAdjust is not 2 like
            // cash: the cash discount stays on the payment and it has no card fee. Besides Cash that is the other / third
            // party methods (DoorDash, UberEats...). Gift card, house account, EBT / debit keep their own money and stop.
            bool isCash = method == 1;
            if (method != 1 && !(method == 2 && before.IsCard))
            {
                DataTable methodRow = LoadRows(cmd, "select * from PaymentMethods where PaymentMethodID = @id", method);
                int methodType = methodRow.Rows.Count == 1 && methodRow.Columns.Contains("PaymentMethodType") ? Utility.GetIntFromRow("PaymentMethodType", methodRow.Rows[0]) : 0;
                bool otherMethod = method != 2 && method != 3 && method != -5 && methodType != 2 && methodType != 3 && methodType != -5 && methodRow.Rows.Count == 1;
                if (!otherMethod)
                    throw new RefundStop($"A ticket with {what} is only worked out again for a cash, card or other (third party) payment." + manual);
                // SaleWorkItem: the POS refuses a partial refund when a custom payment carries more SVC fee than cash discount.
                if (RowValue(payment, "SVCFeeAmount") - RowValue(payment, "CashDiscountAmount") > 0)
                    throw new RefundStop("This ticket was paid with a custom payment method that carries an SVC fee; the POS does not allow a partial refund on it either.");
                isCash = true;
            }
            if (isCash)
            {
                // The POS treats a non-card method with CashAdjust 2 like a card (no cash discount, a card fee).
                cmd.CommandText = "if col_length('PaymentMethods', 'CashAdjust') is not null select CashAdjust from PaymentMethods where PaymentMethodID = @m";
                cmd.Parameters.AddWithValue("@m", method);
                object cashAdjust = cmd.ExecuteScalar();
                cmd.Parameters.Clear();
                if (Utility.GetIntFromObject(cashAdjust) == 2)
                    throw new RefundStop("The payment method is set to charge like a card (CashAdjust 2)." + manual);
            }

            bool svcIsPercent = ConfigText(cmd, "CreditCardConfigValue.SVCFeeType") == "1";
            bool taxInFee = ConfigText(cmd, "CreditCardConfigValue.TaxIncludeInSVCFee") == "1";
            int mode = receipt.Table.Columns.Contains("CreditCardFeeMode") && receipt["CreditCardFeeMode"] != DBNull.Value
                ? Utility.GetIntFromRow("CreditCardFeeMode", receipt) : (int)ConfigNumber(cmd, "SystemConfigValue.CreditCardFeeMode");
            if (mode == 2 || ConfigText(cmd, "SystemConfigValue.EnableSurcharge") == "1")
                throw new RefundStop("The store charges a card surcharge." + manual);
            if (ConfigText(cmd, "SystemConfigValue.EnableDualPrice") == "1" && ConfigNumber(cmd, "CreditCardConfigValue.DualPricePercent") > 0)
                throw new RefundStop("The store uses dual price." + manual);
            if (before.Lines.Columns.Contains("TaxType")
                && before.Lines.Rows.Cast<DataRow>().Any(r => Utility.GetIntFromRow("Status", r) != 2 && Utility.GetIntFromRow("TaxType", r) == 1 && Utility.GetDecimalFromRow("TaxAmount", r) != 0))
                throw new RefundStop("This ticket has a VAT line." + manual);

            // The POS refuses a partial refund on a ticket with a negative or payout item (it is left out of every fee base).
            DataTable negative = LoadRows(cmd, "select count(*) n from SaleReceiptDetails d join Items i on i.ItemID = d.ItemID " +
                "where d.SaleReceiptID = @id and d.Status <> 2 and i.DeptDeptID in (-1, -3)", receipt["SaleReceiptID"]);
            if (Convert.ToInt32(negative.Rows[0]["n"]) > 0)
                throw new RefundStop($"This ticket has {what} and a negative or payout item; the POS does not allow a partial refund on it either." + manual);

            decimal svcConfig = ConfigNumber(cmd, "CreditCardConfigValue.SVCFee");
            CardFeeRules rules = new CardFeeRules();
            if (hasCardFees)
            {
                if (!svcIsPercent)
                    throw new RefundStop("The store's SVC fee is not a percent." + manual);
                if (taxInFee)
                    throw new RefundStop("The store includes the tax in the SVC fee." + manual);
                if (method == 1 && (ConfigText(cmd, "SystemConfigValue.CashRoundingEnabled") ?? "0") != "0")
                    throw new RefundStop("The store rounds cash payments." + manual);
                // The fees are worked out again with the percents saved on the ticket (what the customer was charged at the
                // sale), not the store's current ones. The POS refuses a refund once those differ (CASH_DISCOUNT_INFORMATION
                // ... WAS_CHANGED; for a kiosk ticket only the SVC fee percent), so these tickets could not be refunded there;
                // the check below that the saved fees come out of the formula with these percents, to the cent, still holds.
                rules.SvcPercent = RowValue(receipt, "SVCFeePercent");
                rules.CashPercent = RowValue(receipt, "CashDiscountPercent");
                // Cash discount percent not the SVC fee's, paid in cash: the POS refund shares the cash discount paid over the
                // lines again (CalculateCashDiscountPerItem). Worked out the same way for a single payment.
                if (multi && isCash && rules.SvcPercent != rules.CashPercent && (RowValue(receipt, "CashDiscountAmount") != 0 || RowValue(payment, "CashDiscountAmount") != 0))
                    throw new RefundStop("The cash discount percent differs from the SVC fee percent, so the POS shares the cash discount per item." + manual);

                // Tax on the SVC fee (SetupWorkItem): the custom fee tax code has a rate and the store charges an SVC fee.
                string taxCode = ConfigText(cmd, "CreditCardConfigValue.TaxCodeIDForCustomFee");
                if (!string.IsNullOrWhiteSpace(taxCode) && taxCode != "0")
                {
                    DataTable rates = LoadRows(cmd, "select a.SingleTaxRatePercentage from TaxCodeDetails d join TaxAuthorities a on a.TaxAuthorityID = d.TaxAuthorityID where d.TaxCodeID = @id", taxCode);
                    if (rates.Rows.Count > 1)
                        throw new RefundStop("The SVC fee tax code has more than one tax rate." + manual);
                    if (rates.Rows.Count == 1)
                        rules.TaxRate = Utility.GetDecimalFromRow("SingleTaxRatePercentage", rates.Rows[0]);
                }
                rules.ApplyTax = rules.SvcPercent > 0 && rules.TaxRate > 0;
            }
            // The SVC fee on the service charges goes by the same percent as the ticket's own SVC fee.
            decimal svcPercent = hasCardFees ? rules.SvcPercent : svcConfig;

            bool receiptInfoTax = false;
            decimal guestsBySplit = -1;
            try
            {
                string info = receipt.Table.Columns.Contains("ReceiptInfo") ? Utility.GetStringFromRow("ReceiptInfo", receipt) : null;
                if (!string.IsNullOrWhiteSpace(info))
                {
                    Newtonsoft.Json.Linq.JObject json = Newtonsoft.Json.Linq.JObject.Parse(info);
                    receiptInfoTax = json.Value<bool?>("IsApplyTaxForSVCFee") ?? false;
                    guestsBySplit = json.Value<decimal?>("NumberOfGuestsBySplit") ?? -1;
                }
            }
            catch (Newtonsoft.Json.JsonException)
            {
                receiptInfoTax = false;
            }

            // ---- service charges -------------------------------------------------------------------------------
            ServiceChargeRules chargeRules = null;
            bool scTaxTable = false;
            if (hasCharges)
            {
                foreach (string column in new[] { "ExtraFeeAmount", "ExtraFeeTaxAmount", "OrderFeeAmount", "OrderFeeValue", "DeliveryFee", "TotalDiscountAmount" })
                    if (RowValue(receipt, column) != 0)
                        throw new RefundStop($"This ticket has a service charge together with {column}; that is not worked out by the tool." + manual);
                if (RowValue(payment, "OrderFeeAmount") != 0)
                    throw new RefundStop("The payment has an order fee; that is not worked out by the tool." + manual);
                if (ConfigText(cmd, "SystemConfigValue.AutoServiceFeeCalculate") == "1")
                    throw new RefundStop("The store works the service fee out per item." + manual);
                if (before.Lines.Rows.Cast<DataRow>().Any(r => Utility.GetIntFromRow("Status", r) != 2 && r.Table.Columns.Contains("IsDeposit") && r["IsDeposit"] != DBNull.Value && Convert.ToBoolean(r["IsDeposit"]))
                    || (receipt.Table.Columns.Contains("IsDeposit") && receipt["IsDeposit"] != DBNull.Value && Convert.ToBoolean(receipt["IsDeposit"])))
                    throw new RefundStop("This is a deposit ticket." + manual);
                foreach (string column in new[] { "SalesOrderFee", "ServiceChargeTaxAmount", "PartyServiceFee", "AreaFee", "ServiceFeePercent", "SaleReceiptType" })
                    if (!receipt.Table.Columns.Contains(column))
                        throw new RefundStop($"This ticket has a service charge but the database has no SaleReceipts.{column}." + manual);

                // Utility.UpdateServiceChargeAndRemoveTaxConfig: which charges the ticket's sale type allows.
                int saleReceiptType = Utility.GetIntFromRow("SaleReceiptType", receipt);
                if (saleReceiptType == 28)
                    throw new RefundStop("This is a gift card ticket." + manual);
                bool removeArea = false, removeManual = false, removeParty = false, removeAuto = false, removeTax = false;
                if (saleReceiptType >= 0)
                {
                    Dictionary<int, int> typeOf = new Dictionary<int, int> { [8] = 0, [10] = 2, [12] = 3, [14] = 4, [16] = 1, [18] = 5, [20] = 6, [21] = 7, [22] = 8, [23] = 9, [24] = 10, [25] = 11, [26] = 12 };
                    int saleTypeID = typeOf.TryGetValue(saleReceiptType, out int t) ? t : 0;
                    DataTable saleType = LoadRows(cmd, "if object_id('SaleTypes') is not null select RemoveTax from SaleTypes where SaleTypeID = @id", saleTypeID);
                    if (saleType.Rows.Count != 1)
                        throw new RefundStop($"The sale type {saleTypeID} of this ticket is not set up in SaleTypes." + manual);
                    removeTax = saleType.Rows[0]["RemoveTax"] != DBNull.Value && Convert.ToBoolean(saleType.Rows[0]["RemoveTax"]);
                    DataTable allowed = LoadRows(cmd, "if object_id('SaleTypeDetails') is not null select ServiceChargeID from SaleTypeDetails where SaleTypeID = @id", saleTypeID);
                    HashSet<int> on = new HashSet<int>(allowed.Rows.Cast<DataRow>().Select(r => Convert.ToInt32(r["ServiceChargeID"])));
                    removeArea = !on.Contains(1);
                    removeManual = !on.Contains(2);
                    removeParty = !on.Contains(3);
                    removeAuto = !on.Contains(4);
                }
                if (receipt.Table.Columns.Contains("StatusSaleReceipt") && Utility.GetIntFromRow("StatusSaleReceipt", receipt) == 1)
                    removeTax = true;

                // Party fee only for a party big enough (MasterSaleReceipt.CalculateExtraCharge).
                decimal guests = RowValue(receipt, "GuestsNum");
                // MasterSaleReceipt.ReferenceSale is SaleReceipts.RefSaleReceiptID (a split ticket).
                if (receipt.Table.Columns.Contains("RefSaleReceiptID") && !string.IsNullOrWhiteSpace(Utility.GetStringFromRow("RefSaleReceiptID", receipt)) && guestsBySplit != -1)
                    guests = guestsBySplit;
                decimal minimumParty = ConfigNumber(cmd, "SystemConfigValue.MinimumPartySize");

                chargeRules = new ServiceChargeRules
                {
                    AddItemTax = ConfigText(cmd, "SystemConfigValue.CalculateExtraFeeBeforeTax") == "0",
                    PartyOn = !removeParty && (guests >= minimumParty || minimumParty == 0),
                    AreaOn = !removeArea,
                    ManualOn = !removeManual,
                    AutoOn = !removeAuto,
                    AutoPercent = RowValue(receipt, "AutoGratuityPercent"),
                    RemoveTax = removeTax,
                    PartyPercent = RowValue(receipt, "PartyServiceFee"),
                    AreaPercent = RowValue(receipt, "AreaFee"),
                    ServicePercent = RowValue(receipt, "ServiceFeePercent"),
                    ServiceFixed = RowValue(receipt, "ServiceFee"),
                };
                cmd.Parameters.Clear();
                cmd.CommandText = "select case when object_id('ChargeTypeTaxes') is not null and object_id('TaxCodes') is not null then 1 else 0 end";
                scTaxTable = Convert.ToInt32(cmd.ExecuteScalar()) == 1;
                if (scTaxTable)
                {
                    DataTable taxRows = LoadRows(cmd, "select cast(t.TaxCodeID as nvarchar(50)) TaxCodeID, isnull(ta.SingleTaxRatePercentage, 0) Rate from TaxCodes t " +
                        "left join TaxCodeDetails td on t.TaxCodeID = td.TaxCodeID left join TaxAuthorities ta on td.TaxAuthorityID = ta.TaxAuthorityID " +
                        "where t.TaxCodeID in (select TaxCodeID from ChargeTypeTaxes where ChargeTypeID = @id) order by t.SortOrder", 1);
                    chargeRules.TaxRows = taxRows.Rows.Cast<DataRow>()
                        .Select(r => new KeyValuePair<string, decimal>(Utility.GetStringFromRow("TaxCodeID", r).Trim(), Utility.GetDecimalFromRow("Rate", r))).ToList();
                }
            }

            // ---- the formulas must give back what is saved now, to the cent -------------------------------------
            decimal total = Utility.GetDecimalFromRow("TotalAmount", receipt), tax = Utility.GetDecimalFromRow("TaxAmount", receipt);
            List<string> off = new List<string>();
            Action<string, decimal, decimal> same = (name, saved, formula) => { if (saved != formula) off.Add($"{name} {saved:0.00##} (formula {formula:0.00##})"); };
            decimal[] now = rules.For(total, tax);
            // Paid with several payments, the ticket's SVC fee is the payments' own added up (each rounded on its amount): it
            // may be a cent per payment off the formula on the whole ticket. Its cash discount is no money then (what was given
            // back is CashDiscountPaidAmount, checked against the payments below).
            decimal svcSaved = RowValue(receipt, "SVCFeeAmount"), svcTaxSaved = RowValue(receipt, "SVCFeeTaxAmount");
            decimal slack = multi ? 0.01m * (others.Count + 1) : 0;
            Action<string, decimal, decimal> near = (name, saved, formula) => { if (Math.Abs(saved - formula) > slack) off.Add($"{name} {saved:0.00##} (formula {formula:0.00##})"); };
            // An earlier refund of this tool that kept the SVC fee (on a card) leaves the saved fees above the formula by what
            // it kept. Refunding with the SVC fee now gives back only the SVC fee of these items (what the formula takes off):
            // the part kept before stays kept. Only for a ticket the audit log shows such a refund on; anything else off the
            // formula still stops.
            decimal[] kept = new decimal[4];
            if (!keepSvc && hasCardFees && before.IsCard && svcSaved - now[0] > slack && KeptSvcFeeBefore(cmd, receipt["SaleReceiptID"]))
            {
                decimal cdTaxSaved = RowValue(receipt, "CashDiscountTaxAmount");
                kept = new[] { svcSaved - now[0], svcTaxSaved - now[1], RowValue(receipt, "CashDiscountAmount") - now[2], cdTaxSaved == 0 ? 0 : cdTaxSaved - now[3] };
                if (kept.Any(k => k < 0))
                    kept = new decimal[4];
            }
            // SVC fee kept: it is left exactly as saved, so it is checked against the payments, not the formula (an earlier
            // refund that kept it leaves it above the formula for what is left).
            if (!keepSvc)
            {
                near("ticket SVC fee", svcSaved, now[0] + kept[0]);
                near("ticket SVC fee tax", svcTaxSaved, now[1] + kept[1]);
            }
            if (!multi && !keepSvc)
                same("ticket cash discount", RowValue(receipt, "CashDiscountAmount"), now[2] + kept[2]);
            // A ticket paid by card is saved with no cash discount tax (the card payment carries none), even when the SVC fee
            // is taxed and the formula gives one: keep it at 0 then, as it was saved.
            bool anyCard = !isCash || others.Any(r => RowValue(r, "CashDiscountAmount") == 0 && RowValue(r, "SVCFeeAmount") != 0);
            bool cdTaxZero = anyCard && now[3] != 0 && RowValue(receipt, "CashDiscountTaxAmount") == 0;
            if (!multi && !keepSvc)
                same("ticket cash discount tax", RowValue(receipt, "CashDiscountTaxAmount"), cdTaxZero ? 0 : now[3] + kept[3]);
            same("ticket SVC fee paid", RowValue(receipt, "SVCFeePaidAmount"), svcSaved);
            same("ticket paid", RowValue(receipt, "PaidAmount"), total);
            if (!multi)
            {
                same("ticket cash discount paid", RowValue(receipt, "CashDiscountPaidAmount"), isCash && now[2] > 0 ? now[2] : 0);
                same("payment SVC fee", RowValue(payment, "SVCFeeAmount"), keepSvc ? svcSaved : now[0] + kept[0]);
                same("payment SVC fee tax", RowValue(payment, "SVCFeeTaxAmount"), keepSvc ? svcTaxSaved : now[1] + kept[1]);
                same("payment cash discount", RowValue(payment, "CashDiscountAmount"), isCash ? now[2] : 0);
                same("payment cash discount tax", RowValue(payment, "CashDiscountTaxAmount"), isCash ? now[3] : 0);
                same("payment amount", Utility.GetDecimalFromRow("AmountTendered", payment) - RowValue(payment, "AmountReturn"), total);
                // Cash discount shared over the lines (percents differing, paid in cash): the lines add up to what was paid.
                if (isCash && RowValue(receipt, "SVCFeePercent") != RowValue(receipt, "CashDiscountPercent") && RowValue(receipt, "CashDiscountPaidAmount") > 0)
                {
                    if (!before.Lines.Columns.Contains("CashDiscountPerItem"))
                        throw new RefundStop("This ticket shares its cash discount over the items but the database has no SaleReceiptDetails.CashDiscountPerItem." + manual);
                    same("lines cash discount", before.Lines.Rows.Cast<DataRow>().Where(r => Utility.GetIntFromRow("Status", r) != 2).Sum(r => RowValue(r, "CashDiscountPerItem")),
                        RowValue(receipt, "CashDiscountPaidAmount"));
                }
            }
            else
            {
                // Paid with several payments: each carries the SVC fee on its own amount, and a cash-like one the same
                // cash discount back (so the percents must be the same); the payments add up to the ticket.
                if (isCash && rules.SvcPercent != rules.CashPercent)
                    throw new RefundStop("The cash discount percent differs from the SVC fee percent, so the POS shares the cash discount per item." + manual);
                same("payments SVC fee", otherSum("SVCFeeAmount") + RowValue(payment, "SVCFeeAmount"), svcSaved);
                same("payments SVC fee tax", otherSum("SVCFeeTaxAmount") + RowValue(payment, "SVCFeeTaxAmount"), svcTaxSaved);
                same("ticket cash discount paid = payments", RowValue(receipt, "CashDiscountPaidAmount"), otherSum("CashDiscountAmount") + RowValue(payment, "CashDiscountAmount"));
                same("ticket cash discount tax paid = payments", RowValue(receipt, "CashDiscountTaxPaidAmount"), otherSum("CashDiscountTaxAmount") + RowValue(payment, "CashDiscountTaxAmount"));
                same("payment cash discount", RowValue(payment, "CashDiscountAmount"), isCash ? RowValue(payment, "SVCFeeAmount") : 0);
                same("payment cash discount tax", RowValue(payment, "CashDiscountTaxAmount"), isCash ? RowValue(payment, "SVCFeeTaxAmount") : 0);
                same("payments amount", others.Sum(r => Utility.GetDecimalFromRow("AmountTendered", r) - RowValue(r, "AmountReturn"))
                    + Utility.GetDecimalFromRow("AmountTendered", payment) - RowValue(payment, "AmountReturn"), total);
                if (RowValue(payment, "SVCFeeAmount") < 0 || others.Any(r => RowValue(r, "SVCFeeAmount") < 0))
                    off.Add("a payment with a negative SVC fee");
            }

            decimal merchantPercent = RowValue(payment, "MerchantFeePercent");
            decimal storeMerchantPercent = ConfigNumber(cmd, "CreditCardConfigValue.MerchantFee");
            bool serverApplyNow = receiptInfoTax || RowValue(receipt, "SVCFeeTaxAmount") != 0;
            if (serverApplyNow && taxInFee && hasCharges)
                throw new RefundStop("The store includes the tax in the SVC fee." + manual);
            // The ticket tax the SVC fee tax was worked on is shared over the payments (CalculateTaxAmountByPaymentModeTaxCustomFee).
            // (Not with the SVC fee kept: those stay as saved, on the tax the kept fee was worked on.)
            if (multi && serverApplyNow && !keepSvc)
                same("payments TaxAmountByPaymentModeTaxCustomFee", otherSum("TaxAmountByPaymentModeTaxCustomFee") + RowValue(payment, "TaxAmountByPaymentModeTaxCustomFee"), tax);

            ServiceCharges chargesNow = new ServiceCharges(), chargesAfter = new ServiceCharges();
            decimal totalNew, taxNew;
            if (hasCharges)
            {
                List<Tuple<DataRow, decimal>> linesNow = before.Lines.Rows.Cast<DataRow>().Where(r => Utility.GetIntFromRow("Status", r) != 2)
                    .Select(r => Tuple.Create(r, (decimal)Convert.ToDouble(r["Quantity"] == DBNull.Value ? 0 : r["Quantity"]))).ToList();
                // Comp lines are not in the ticket total (nor in the service charge base).
                decimal itemsExt = linesNow.Where(l => !IsComp(l.Item1)).Sum(l => Utility.GetDecimalFromRow("ExtendedPrice", l.Item1));
                decimal itemsTax = linesNow.Where(l => !IsComp(l.Item1)).Sum(l => Utility.GetDecimalFromRow("TaxAmount", l.Item1));
                chargesNow = chargeRules.For(ChargeBase(linesNow), itemsTax);
                same("party service fee", RowValue(receipt, "PartyServiceFeeAmount"), chargesNow.Party);
                same("party service fee tax", RowValue(receipt, "PartyServiceFeeTaxAmount"), chargesNow.PartyTax);
                same("area fee", RowValue(receipt, "AreaFeeAmount"), chargesNow.Area);
                same("area fee tax", RowValue(receipt, "AreaFeeTaxAmount"), chargesNow.AreaTax);
                same("service fee", RowValue(receipt, "ServiceFee"), chargesNow.Service);
                same("service fee tax", RowValue(receipt, "ServiceFeeTaxAmount"), chargesNow.ServiceTax);
                same("auto gratuity", RowValue(receipt, "AutoGratuityAmount"), chargesNow.Auto);
                same("auto gratuity tax", RowValue(receipt, "AutoGratuityTaxAmount"), chargesNow.AutoTax);
                same("service charge tax", RowValue(receipt, "ServiceChargeTaxAmount"), chargesNow.Tax);
                same("service charge tax rate", RowValue(receipt, "ServiceChargeTaxRate"), chargesNow.TaxRate);
                same("sales order fee", RowValue(receipt, "SalesOrderFee"), chargesNow.Total);
                same("ticket total = lines + service charges", total, itemsExt + itemsTax + chargesNow.Total + chargesNow.Tax);
                same("ticket tax = lines + service charge tax", tax, itemsTax + chargesNow.Tax);
                if (receipt.Table.Columns.Contains("ServiceChargeTaxCodeID") && (Utility.GetStringFromRow("ServiceChargeTaxCodeID", receipt) ?? "").Trim() != chargesNow.TaxCodeID)
                    off.Add($"service charge tax code {Utility.GetStringFromRow("ServiceChargeTaxCodeID", receipt)} (formula {chargesNow.TaxCodeID})");

                // The service charge tax rows saved with the ticket.
                cmd.Parameters.Clear();
                cmd.CommandText = "select case when object_id('SaleReceiptServiceChargeTaxDetails') is not null then 1 else 0 end";
                if (Convert.ToInt32(cmd.ExecuteScalar()) == 1)
                {
                    DataTable saved = LoadRows(cmd, "select cast(ServiceChargeTaxCodeID as nvarchar(50)) code, ServiceChargeTaxRate rate, ServiceFeeTaxAmount s, PartyServiceFeeTaxAmount p, AreaFeeTaxAmount a, " +
                        "AutoGratuityTaxAmount g, ServiceFee sa, PartyServiceFeeAmount pa, AreaFeeAmount aa, AutoGratuityAmount ga from SaleReceiptServiceChargeTaxDetails where SaleReceiptID = @id", receipt["SaleReceiptID"]);
                    List<string> want = chargesNow.Rows.Select(r => $"{r.Code}|{r.Rate:0.####}|{r.ServiceTax:0.00}|{r.PartyTax:0.00}|{r.AreaTax:0.00}|{r.AutoTax:0.00}|" +
                        $"{chargesNow.Service:0.00}|{chargesNow.Party:0.00}|{chargesNow.Area:0.00}|{chargesNow.Auto:0.00}").OrderBy(x => x).ToList();
                    List<string> have = saved.Rows.Cast<DataRow>().Select(r => $"{Utility.GetStringFromRow("code", r).Trim()}|{Utility.GetDecimalFromRow("rate", r):0.####}|{Utility.GetDecimalFromRow("s", r):0.00}|" +
                        $"{Utility.GetDecimalFromRow("p", r):0.00}|{Utility.GetDecimalFromRow("a", r):0.00}|{Utility.GetDecimalFromRow("g", r):0.00}|" +
                        $"{Utility.GetDecimalFromRow("sa", r):0.00}|{Utility.GetDecimalFromRow("pa", r):0.00}|{Utility.GetDecimalFromRow("aa", r):0.00}|{Utility.GetDecimalFromRow("ga", r):0.00}").OrderBy(x => x).ToList();
                    if (!want.SequenceEqual(have))
                        off.Add($"service charge tax rows [{string.Join("; ", have)}] (formula [{string.Join("; ", want)}])");
                }

                List<Tuple<DataRow, decimal>> linesAfter = LinesAfterRefund(before).ToList();
                decimal itemsTaxAfter = itemsTax - refundTax;
                chargesAfter = chargeRules.For(ChargeBase(linesAfter), itemsTaxAfter);
                totalNew = itemsExt - (refundTotal - refundTax) + itemsTaxAfter + chargesAfter.Total + chargesAfter.Tax;
                taxNew = itemsTaxAfter + chargesAfter.Tax;
            }
            else
            {
                // The POS builds the total again from the lines, so the saved total must be the charged lines.
                same("ticket total = lines", total, before.ChargedLinesTotal);
                same("ticket tax = lines tax", tax, before.ChargedLinesTax);
                totalNew = total - refundTotal;
                taxNew = tax - refundTax;
            }

            // The payment's service charge columns must be what ReUpdateServiceCharge gives for the ticket as saved.
            // The payment holding the service charges (the chosen one, or another of a ticket paid several ways): card or not,
            // and its own card fee rate.
            bool holderIsCard = chargeHolder == payment ? before.IsCard : chargeHolder != null && Utility.GetIntFromRow("PaymentMethodID", chargeHolder) == 2;
            decimal holderPercent = chargeHolder == null ? 0 : RowValue(chargeHolder, "MerchantFeePercent");
            Dictionary<string, decimal> paymentNow = PaymentServiceCharges(chargesNow, holderIsCard, serverApplyNow, svcPercent, svcIsPercent, holderPercent, storeMerchantPercent);
            foreach (DataRow row in new[] { payment }.Concat(others))
            {
                bool holds = row == chargeHolder;
                string name = row == payment ? "payment " : $"payment {Utility.GetStringFromRow("SaleReceiptPaymentDetailID", row)} ";
                foreach (var column in paymentNow)
                {
                    // Only the service charge amounts are compared. The SVC fee / card fee shares (SVCFeeFor*, MerchantFeeFor*)
                    // are spread differently when the ticket is paid (the rounding cent moves between them) than when the POS
                    // refund rewrites them (ReUpdateServiceCharge, no spreading), and they follow the store rate of the day.
                    if (column.Key.StartsWith("SVCFeeFor", StringComparison.Ordinal) || column.Key.StartsWith("MerchantFeeFor", StringComparison.Ordinal))
                        continue;
                    if (row.Table.Columns.Contains(column.Key))
                        same(name + column.Key, RowValue(row, column.Key), holds ? column.Value : 0);
                }
            }

            if (off.Count > 0)
                throw new RefundStop($"The fees on this ticket do not match the POS formulas ({string.Join(", ", off)})." + manual);

            // SVC fee kept: the fees after the refund are the saved ones, so nothing of them goes back to the card.
            decimal[] after = keepSvc
                ? new[] { svcSaved, svcTaxSaved, RowValue(receipt, "CashDiscountAmount"), RowValue(receipt, "CashDiscountTaxAmount") }
                : rules.For(totalNew, taxNew);
            // What an earlier refund kept stays on top of the formula (0 otherwise).
            if (!keepSvc)
                for (int i = 0; i < 4; i++)
                    after[i] += kept[i];
            // (A refund larger than the payment is stopped by the caller, with that reason.)
            bool paymentCovers = Utility.GetDecimalFromRow("AmountTendered", payment) - RowValue(payment, "AmountReturn") - (total - totalNew) >= 0;
            if (multi && paymentCovers && (after[0] - otherSum("SVCFeeAmount") < 0 || after[1] - otherSum("SVCFeeTaxAmount") < 0))
                throw new RefundStop("After the refund the ticket's SVC fee is less than what the other payments carry; refund from another payment." + manual);
            bool serverApply = receiptInfoTax || after[1] != 0;
            return new RefundFeePlan
            {
                Rules = rules,
                IsCash = isCash,
                IsCard = before.IsCard,
                HasCardFees = hasCardFees,
                HasCharges = hasCharges,
                KeepSvcFee = keepSvc,
                Receipt = receipt,
                Payment = payment,
                TotalOld = total,
                TaxOld = tax,
                TotalNew = totalNew,
                TaxNew = taxNew,
                SvcOld = svcSaved,
                CdOld = keepSvc ? after[2] : now[2] + kept[2],
                KeptSvc = kept[0],
                KeptCd = kept[2],
                SvcNew = after[0],
                SvcTaxNew = after[1],
                CdNew = after[2],
                CdTaxNew = after[3],
                KeepCdTaxZero = !keepSvc && cdTaxZero,
                Multi = multi,
                // SaleReceipt_New.CalculateCashDiscountPerItem runs on the ticket's percents and the cash discount paid after the refund.
                CdPerItem = hasCardFees && isCash && !multi && RowValue(receipt, "SVCFeePercent") != RowValue(receipt, "CashDiscountPercent") && after[2] > 0,
                OtherSvc = otherSum("SVCFeeAmount"),
                OtherSvcTax = otherSum("SVCFeeTaxAmount"),
                OtherCd = otherSum("CashDiscountAmount"),
                OtherCdTax = otherSum("CashDiscountTaxAmount"),
                OtherTaxByPayment = otherSum("TaxAmountByPaymentModeTaxCustomFee"),
                Charges = chargesAfter,
                // SaleReceipt_New.ResolveIsApplyTaxCustomFee, on the ticket as the POS saves it.
                ServerApplyTax = serverApply,
                PaymentCharges = PaymentServiceCharges(chargeHolder == payment ? chargesAfter : new ServiceCharges(), before.IsCard, serverApply, svcPercent, svcIsPercent, merchantPercent, storeMerchantPercent),
                ChargeHolder = chargeHolder != null && chargeHolder != payment && hasCharges ? chargeHolder : null,
                HolderCharges = chargeHolder != null && chargeHolder != payment && hasCharges
                    ? PaymentServiceCharges(chargesAfter, holderIsCard, serverApply, svcPercent, svcIsPercent, holderPercent, storeMerchantPercent)
                        .Where(v => chargeHolder.Table.Columns.Contains(v.Key)).ToDictionary(v => v.Key, v => v.Value)
                    : null,
            };
        }

        /// <summary>
        /// SaleReceipt_New.SaveServiceChargeTaxDetails: the ticket's SaleReceiptServiceChargeTaxDetails rows are replaced by one row
        /// per service charge tax (none when the service charges carry no tax). Nothing on databases without the table.
        /// </summary>
        private static void SaveServiceChargeTaxRows(SqlCommand cmd, object saleReceiptID, ServiceCharges charges)
        {
            DataTable columns = LoadRows(cmd, "select name from sys.columns where object_id = object_id(@id)", "SaleReceiptServiceChargeTaxDetails");
            HashSet<string> has = new HashSet<string>(columns.Rows.Cast<DataRow>().Select(r => r["name"].ToString()), StringComparer.OrdinalIgnoreCase);
            if (has.Count == 0)
                return;

            List<SqlParameter> parameters = new List<SqlParameter> { new SqlParameter("@sid", saleReceiptID) };
            System.Text.StringBuilder sql = new System.Text.StringBuilder("delete from SaleReceiptServiceChargeTaxDetails where SaleReceiptID = @sid; ");
            int n = 0;
            foreach (var row in charges.Rows)
            {
                Dictionary<string, object> values = new Dictionary<string, object>
                {
                    ["SaleReceiptServiceChargeTaxDetailID"] = Guid.NewGuid(),
                    ["SaleReceiptID"] = saleReceiptID,
                    ["ServiceChargeTaxCodeID"] = row.Code,
                    ["ServiceChargeTaxRate"] = row.Rate,
                    ["ServiceFee"] = charges.Service,
                    ["ServiceFeeTaxAmount"] = row.ServiceTax,
                    ["PartyServiceFeeAmount"] = charges.Party,
                    ["PartyServiceFeeTaxAmount"] = row.PartyTax,
                    ["AreaFeeAmount"] = charges.Area,
                    ["AreaFeeTaxAmount"] = row.AreaTax,
                    ["AutoGratuityAmount"] = charges.Auto,
                    ["AutoGratuityTaxAmount"] = row.AutoTax,
                    ["ExtraFeeAmount"] = 0m,
                    ["ExtraFeeTaxAmount"] = 0m,
                    ["DeliveryFee"] = 0m,
                    ["DeliveryFeeTaxAmount"] = 0m,
                    ["OrderFeeAmount"] = 0m,
                    ["OrderFeeTaxAmount"] = 0m,
                };
                List<string> names = values.Keys.Where(has.Contains).ToList();
                sql.Append($"insert into SaleReceiptServiceChargeTaxDetails ({string.Join(", ", names)}) values ({string.Join(", ", names.Select(c => $"@r{n}_{c}"))}); ");
                foreach (string c in names)
                    parameters.Add(new SqlParameter($"@r{n}_{c}", values[c]));
                n++;
            }
            ExecuteLogged(cmd, sql.ToString(), parameters.ToArray());
        }

        /// <summary>
        /// The card row's CreditCardInfo with the SVC fee amounts of the refund and its new card fee (null when there is
        /// nothing to change). MerchantFee in the JSON is the card fee as an amount (it equals the row's MerchantFee on
        /// kiosk and POS sales alike), so it follows the fee only while it still is that amount; a percent is left alone.
        /// </summary>
        private static string WithCardInfoFees(string info, RefundFeePlan fees, decimal oldMerchantFee, decimal? newMerchantFee)
        {
            if (string.IsNullOrWhiteSpace(info))
                return null;
            try
            {
                Newtonsoft.Json.Linq.JObject json = Newtonsoft.Json.Linq.JObject.Parse(info);
                bool changed = false;
                if (fees != null)
                {
                    // Paid with several payments, the JSON holds either this payment's SVC fee or the whole ticket's:
                    // it follows the one it holds (anything but this payment's is the ticket's).
                    Newtonsoft.Json.Linq.JToken saved = json["SVCFeeAmount"];
                    bool ticketWide = fees.Multi && saved != null
                        && (saved.Type == Newtonsoft.Json.Linq.JTokenType.Float || saved.Type == Newtonsoft.Json.Linq.JTokenType.Integer)
                        && saved.ToObject<decimal>() != fees.PaySvcOld;
                    // Written with two decimals, as the POS writes them (a money column read back carries four).
                    json["SVCFeeAmount"] = Math.Round(ticketWide ? fees.SvcNew : fees.PaySvcNew, 2);
                    json["SVCFeeTaxAmount"] = Math.Round(ticketWide ? fees.SvcTaxNew : fees.PaySvcTaxNew, 2);
                    changed = true;
                }
                Newtonsoft.Json.Linq.JToken fee = json["MerchantFee"];
                if (newMerchantFee.HasValue && newMerchantFee.Value != oldMerchantFee && fee != null
                    && (fee.Type == Newtonsoft.Json.Linq.JTokenType.Float || fee.Type == Newtonsoft.Json.Linq.JTokenType.Integer)
                    && fee.ToObject<decimal>() == oldMerchantFee)
                {
                    json["MerchantFee"] = Math.Round(newMerchantFee.Value, 2);
                    changed = true;
                }
                return changed ? json.ToString(Newtonsoft.Json.Formatting.None) : null;
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return null;
            }
        }

        /// <summary>True when the audit log shows an earlier "Refund items" of this ticket that kept the SVC fee.</summary>
        private static bool KeptSvcFeeBefore(SqlCommand cmd, object saleReceiptID)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = $"if object_id('dbo.{AuditLog.TableName}', 'U') is not null select count(*) from dbo.{AuditLog.TableName} " +
                "where SaleReceiptID = @id and Action = 'Refund items' and Summary like '%SVC fee not refunded%' else select 0";
            cmd.Parameters.AddWithValue("@id", Convert.ToString(saleReceiptID));
            int found = Convert.ToInt32(cmd.ExecuteScalar());
            cmd.Parameters.Clear();
            return found > 0;
        }

        private static string ConfigText(SqlCommand cmd, string name)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = "if object_id('Configurations') is not null select top 1 ConfigurationValue from Configurations where ConfigurationName = @n";
            cmd.Parameters.AddWithValue("@n", name);
            object value = cmd.ExecuteScalar();
            cmd.Parameters.Clear();
            return value == null || value == DBNull.Value ? null : value.ToString().Trim();
        }

        private static decimal ConfigNumber(SqlCommand cmd, string name)
        {
            return decimal.TryParse(ConfigText(cmd, name), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal value) ? value : 0;
        }

        /// <summary>
        /// True when the card row carries a merchant fee the POS did not work out: the payment has no fee and no rate,
        /// and the store rate is 0. Seen on online orders (Merchant IsPhone, keyed in), where the web host writes
        /// 3.846% of the card total; the POS formula would wrongly give 0 for them.
        /// </summary>
        private static bool IsHostCardFee(SqlCommand sqlCommand, DataRow payment, DataRow sale)
        {
            Func<DataRow, string, decimal> value = (row, column) =>
                row != null && row.Table.Columns.Contains(column) ? Utility.GetDecimalFromRow(column, row) : 0;
            if (value(sale, "MerchantFee") == 0 || value(payment, "MerchantFee") != 0 || value(payment, "MerchantFeePercent") != 0)
                return false;
            return ConfigNumber(sqlCommand, "CreditCardConfigValue.MerchantFee") == 0;
        }

        /// <summary>The host fee kept in the same share of the card total: fee × new total / old total, rounded half up.</summary>
        private static decimal ScaleHostCardFee(decimal fee, decimal oldTotal, decimal newTotal)
        {
            if (oldTotal <= 0 || newTotal <= 0) return 0;
            return Math.Round(fee * newTotal / oldTotal, 2, MidpointRounding.AwayFromZero);
        }

        private static decimal? RefundMerchantFee(SqlCommand sqlCommand, DataRow payment, DataRow sale, decimal newTendered, decimal newSvcFee)
        {
            Func<DataRow, string, decimal> value = (row, column) =>
                row != null && row.Table.Columns.Contains(column) ? Utility.GetDecimalFromRow(column, row) : 0;

            if (value(payment, "MerchantFee") == 0 && value(sale, "MerchantFee") == 0)
                return null;

            decimal amount = newTendered + newSvcFee + value(payment, "Gratuity");
            decimal percent = value(payment, "MerchantFeePercent");
            if (percent > 0)
                return amount <= 0 ? 0 : Math.Round(amount * (percent / 100), 2);

            // No rate stored on the payment (older rows): the POS falls back to the store rate, without the amount guard.
            sqlCommand.Parameters.Clear();
            sqlCommand.CommandText = "if object_id('Configurations') is not null " +
                "select top 1 ConfigurationValue from Configurations where ConfigurationName = 'CreditCardConfigValue.MerchantFee'";
            decimal storeRate = Utility.GetDecimalFromObject(sqlCommand.ExecuteScalar());
            return Math.Round(amount * (storeRate / 100), 2);
        }

        /// <summary>The JSON the POS refund screen stamps into SaleReceiptOriginalInfo (SaleReceipt_New.ConvertSaleMouleToString).</summary>
        private static string BuildOriginalInfo(SqlCommand sqlCommand, DataRow receipt)
        {
            Func<string, decimal> money = column => receipt.Table.Columns.Contains(column) ? Utility.GetDecimalFromRow(column, receipt) : 0;
            decimal taxAmountVAT = 0;
            try
            {
                sqlCommand.Parameters.Clear();
                sqlCommand.CommandText = "select sum(TaxAmount) from SaleReceiptDetails where SaleReceiptID = @id and TaxType = 1 and (Status <> 2 or ISNULL(ReturnCode, '') = '113')";
                sqlCommand.Parameters.AddWithValue("@id", receipt["SaleReceiptID"]);
                taxAmountVAT = Utility.GetDecimalFromObject(sqlCommand.ExecuteScalar());
            }
            catch (SqlException)
            {
                taxAmountVAT = 0; // older databases without TaxType
            }
            finally
            {
                sqlCommand.Parameters.Clear();
            }

            SaleReciptModule original = new SaleReciptModule
            {
                SaleReceiptNumber = Utility.GetStringFromRow("SaleReceiptNumber", receipt),
                TotalAmount = money("TotalAmount"),
                TotalDiscountAmount = money("TotalDiscountAmount"),
                TaxAmount = money("TaxAmount"),
                SalesOrderFee = money("SalesOrderFee"),
                ServiceFee = money("ServiceFee"),
                ServiceFeeTaxAmount = money("ServiceFeeTaxAmount"),
                AreaFeeAmount = money("AreaFeeAmount"),
                AreaFeeTaxAmount = money("AreaFeeTaxAmount"),
                PartyServiceFeeAmount = money("PartyServiceFeeAmount"),
                PartyServiceFeeTaxAmount = money("PartyServiceFeeTaxAmount"),
                AutoGratuityAmount = money("AutoGratuityAmount"),
                AutoGratuityTaxAmount = money("AutoGratuityTaxAmount"),
                ExtraFeeAmount = money("ExtraFeeAmount"),
                ExtraFeeTaxAmount = money("ExtraFeeTaxAmount"),
                ServiceChargeTaxAmount = money("ServiceChargeTaxAmount"),
                SVCFeeAmount = money("SVCFeePaidAmount"),
                SVCFeeTaxAmount = money("SVCFeeTaxPaidAmount"),
                CashDiscountAmount = money("CashDiscountPaidAmount"),
                CashDiscountTaxAmount = money("CashDiscountTaxPaidAmount"),
                TaxAmountVAT = taxAmountVAT,
            };
            return Newtonsoft.Json.JsonConvert.SerializeObject(original, Newtonsoft.Json.Formatting.Indented,
                new Newtonsoft.Json.JsonSerializerSettings { DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore });
        }

        /// <summary>Same totals as UpdateBatchByBatchUnique, but inside the refund transaction.</summary>
        private static void RecalculateBatch(SqlCommand sqlCommand, string merchantDb, string batchUnique)
        {
            string td = merchantDb + ".dbo.TransactionDetail";
            // Same as UpdateBatchByBatchUnique: a batch with no transactions left is removed.
            ExecuteLogged(sqlCommand, $@"
if not exists (select 1 from {td} where BatchUnique = @b)
begin
    delete from {merchantDb}.dbo.Batch where BatchUnique = @b;
    return;
end;
with t as (
    select sum(case when (TranType = 'Sale' or TranType = 'PreAuthCapture') and TranStatus = 'ACTIVE' then Total else 0 end) - sum(case when TranType = 'Return' then Total else 0 end) as Total,
           sum(case when (TranType = 'Sale' or TranType = 'PreAuthCapture') and TranStatus = 'ACTIVE' then SVCFeeForGratuity else 0 end) as TotalSVCFeeForTip,
           sum(case when (TranType = 'Sale' or TranType = 'PreAuthCapture') and TranStatus = 'ACTIVE' then Amount - SVCFee else 0 end) as TotalSales,
           sum(case when (TranType = 'Sale' or TranType = 'PreAuthCapture') and TranStatus = 'ACTIVE' then Gratuity else 0 end) as TotalTips,
           sum(case when (TranType = 'Sale' or TranType = 'PreAuthCapture') and TranStatus = 'ACTIVE' then SVCFee else 0 end) - sum(case when TranType = 'Return' then SVCFee else 0 end) as TotalSVCFeeAmount,
           sum(case when (TranType = 'Sale' or TranType = 'PreAuthCapture') and TranStatus = 'ACTIVE' then Total - MerchantFee else 0 end) - sum(case when TranType = 'Return' then Total else 0 end) as DepositAmount,
           sum(case when (TranType = 'Sale' or TranType = 'PreAuthCapture') and TranStatus = 'ACTIVE' then MerchantFee else 0 end) as MerchantFeeAmount,
           count(ID) as TicketCount
      from {td} where BatchUnique = @b)
update b set Total = t.Total, TotalSVCFeeForTip = t.TotalSVCFeeForTip, TotalSales = t.TotalSales, TotalTips = t.TotalTips,
             TotalSVCFeeAmount = t.TotalSVCFeeAmount, DepositAmount = t.DepositAmount, MerchantFeeAmount = t.MerchantFeeAmount, Quantity = t.TicketCount
  from {merchantDb}.dbo.Batch b with (ROWLOCK) cross join t
 where b.BatchUnique = @b;
declare @batchTotal money = (select Total from {merchantDb}.dbo.Batch where BatchUnique = @b);
if @batchTotal is not null
    update {td} with (ROWLOCK) set BatchTotal = @batchTotal where BatchUnique = @b and ISNULL(BatchTotal, -1) <> @batchTotal;", new SqlParameter("@b", batchUnique));
        }

        private static int ExecuteLoggedCount(SqlCommand sqlCommand, string sql, params SqlParameter[] parameters)
        {
            BLogicLogger.Error($"Run Script for {sqlCommand.Connection.Database} : {sql} [{string.Join(", ", parameters.Select(p => p.ParameterName + "=" + p.Value))}]");
            sqlCommand.Parameters.Clear();
            sqlCommand.CommandText = sql;
            sqlCommand.Parameters.AddRange(parameters);
            int rows = sqlCommand.ExecuteNonQuery();
            AuditLog.Statement(sqlCommand.Connection.Database, sql, parameters);
            sqlCommand.Parameters.Clear();
            return rows;
        }


        /// <summary>
        /// Partial-quantity refund, done the way the POS does it: the original row keeps the remaining
        /// quantity and the refunded share is saved as a copy with Status = 2 / ReturnCode = -113.
        /// Its SaleReceiptDetailTaxDetails rows are split the same way.
        /// </summary>
        private void SplitRefundedQuantity(SqlCommand sqlCommand, ObjectValues item, bool hasTaxDetails, string refundGroupID)
        {
            DataTable dtDetail = LoadRows(sqlCommand, "select * from SaleReceiptDetails where SaleReceiptDetailID = @id", item.SaleReceiptDetailID);
            if (dtDetail.Rows.Count == 0)
                throw new Exception($"SaleReceiptDetail {item.SaleReceiptDetailID} not found.");

            DataRow detail = dtDetail.Rows[0];
            decimal quantity = Utility.GetDecimalFromRow("Quantity", detail);
            decimal extendedPrice = Utility.GetDecimalFromRow("ExtendedPrice", detail);
            decimal taxAmount = Utility.GetDecimalFromRow("TaxAmount", detail);
            Guid refundedDetailID = Guid.NewGuid();
            Dictionary<string, decimal> refundedFinals = SplitFinalColumns(detail, item, quantity, extendedPrice, taxAmount);

            Dictionary<string, object> copy = new Dictionary<string, object>
            {
                ["SaleReceiptDetailID"] = refundedDetailID,
                ["GroupID"] = refundGroupID,
                ["Quantity"] = item.RefundQuantity,
                ["ExtendedPrice"] = item.RefundExtendedPrice,
                ["TaxAmount"] = item.RefundTaxAmount,
                ["ReturnCode"] = "-113",
                ["Status"] = "2",
                ["LastModifyTime"] = DateTime.Now,
            };
            foreach (var final in refundedFinals)
                copy[final.Key] = final.Value;
            InsertCopy(sqlCommand, "SaleReceiptDetails", detail, copy);

            List<SqlParameter> keep = new List<SqlParameter>
            {
                new SqlParameter("@q", quantity - item.RefundQuantity),
                new SqlParameter("@e", extendedPrice - item.RefundExtendedPrice),
                new SqlParameter("@t", taxAmount - item.RefundTaxAmount),
                new SqlParameter("@id", detail["SaleReceiptDetailID"]),
            };
            string keepFinals = "";
            foreach (var final in refundedFinals)
            {
                string p = "@f" + keep.Count;
                keepFinals += $", [{final.Key}] = {p}";
                keep.Add(new SqlParameter(p, Utility.GetDecimalFromRow(final.Key, detail) - final.Value));
            }
            ExecuteLogged(sqlCommand, $"update SaleReceiptDetails set Quantity = @q, ExtendedPrice = @e, TaxAmount = @t{keepFinals} where SaleReceiptDetailID = @id",
                keep.ToArray());

            if (!hasTaxDetails)
                return;

            // SaleReceiptID first: it is the indexed column, so only this ticket's rows are read.
            DataTable dtTax = new DataTable();
            sqlCommand.Parameters.Clear();
            sqlCommand.CommandText = "select * from SaleReceiptDetailTaxDetails where SaleReceiptID = @sid and SaleReceiptDetailID = @id";
            sqlCommand.Parameters.AddWithValue("@sid", detail["SaleReceiptID"]);
            sqlCommand.Parameters.AddWithValue("@id", detail["SaleReceiptDetailID"]);
            using (SqlDataReader reader = sqlCommand.ExecuteReader())
                dtTax.Load(reader);
            sqlCommand.Parameters.Clear();
            if (dtTax.Rows.Count == 0)
                return;

            // Split each tax line by the same share; when the lines add up to the row's tax, push the
            // rounding cent onto the largest line so the copies add up to exactly what the UI showed.
            decimal[] refundTax = new decimal[dtTax.Rows.Count];
            decimal taxLinesTotal = 0, refundTaxTotal = 0;
            int largest = 0;
            for (int i = 0; i < dtTax.Rows.Count; i++)
            {
                decimal lineTax = Utility.GetDecimalFromRow("TaxAmount", dtTax.Rows[i]);
                refundTax[i] = RefundMathPortion(lineTax, item);
                taxLinesTotal += lineTax;
                refundTaxTotal += refundTax[i];
                if (Math.Abs(lineTax) > Math.Abs(Utility.GetDecimalFromRow("TaxAmount", dtTax.Rows[largest])))
                    largest = i;
            }
            if (taxLinesTotal == taxAmount)
                refundTax[largest] += item.RefundTaxAmount - refundTaxTotal;

            for (int i = 0; i < dtTax.Rows.Count; i++)
            {
                DataRow line = dtTax.Rows[i];
                decimal lineQuantity = Utility.GetDecimalFromRow("Quantity", line);
                decimal lineExtended = Utility.GetDecimalFromRow("ExtendedPrice", line);
                decimal lineTax = Utility.GetDecimalFromRow("TaxAmount", line);

                decimal refundLineQuantity = lineQuantity == quantity ? item.RefundQuantity : Math.Round(lineQuantity * item.RefundPart / item.RefundWhole, 2, MidpointRounding.AwayFromZero);
                decimal refundLineExtended = lineExtended == extendedPrice ? item.RefundExtendedPrice : RefundMathPortion(lineExtended, item);

                InsertCopy(sqlCommand, "SaleReceiptDetailTaxDetails", line, new Dictionary<string, object>
                {
                    ["SaleReceiptDetailTaxDetailID"] = Guid.NewGuid(),
                    ["SaleReceiptDetailID"] = refundedDetailID,
                    ["Quantity"] = refundLineQuantity,
                    ["ExtendedPrice"] = refundLineExtended,
                    ["TaxAmount"] = refundTax[i],
                    ["ReturnCode"] = "-113",
                    ["Status"] = "2",
                    ["LastModifyTime"] = DateTime.Now,
                });

                ExecuteLogged(sqlCommand, "update SaleReceiptDetailTaxDetails set Quantity = @q, ExtendedPrice = @e, TaxAmount = @t where SaleReceiptDetailTaxDetailID = @id",
                    new SqlParameter("@q", lineQuantity - refundLineQuantity),
                    new SqlParameter("@e", lineExtended - refundLineExtended),
                    new SqlParameter("@t", lineTax - refundTax[i]),
                    new SqlParameter("@id", line["SaleReceiptDetailTaxDetailID"]));
            }
        }

        /// <summary>The Final* report columns of SaleReceiptDetails (totals per line) that a split must share out.</summary>
        private static readonly string[] FinalColumns = { "FinalQuantity", "FinalDiscountAmount", "FinalCashDiscount", "FinalCoinDiscount",
            "FinalTaxAmount", "FinalTotalSales", "FinalGrossSales", "FinalNetSales", "FinalNetSalesTax" };

        /// <summary>
        /// Refunded share of each Final* column. Values that equal the row's quantity / price / tax / price+tax
        /// take exactly the refunded share of those, so the split row stays consistent with itself.
        /// </summary>
        private static Dictionary<string, decimal> SplitFinalColumns(DataRow row, ObjectValues item, decimal quantity, decimal extendedPrice, decimal taxAmount)
        {
            Dictionary<string, decimal> parts = new Dictionary<string, decimal>();
            foreach (string name in FinalColumns)
            {
                if (!row.Table.Columns.Contains(name) || row[name] == DBNull.Value)
                    continue;

                decimal value = Utility.GetDecimalFromRow(name, row);
                decimal part;
                if (name == "FinalQuantity")
                    part = value == quantity ? item.RefundQuantity : Math.Round(value * item.RefundPart / item.RefundWhole, 2, MidpointRounding.AwayFromZero);
                else if (value == extendedPrice + taxAmount)
                    part = item.RefundExtendedPrice + item.RefundTaxAmount;
                else if (value == extendedPrice)
                    part = item.RefundExtendedPrice;
                else if (value == taxAmount)
                    part = item.RefundTaxAmount;
                else
                    part = RefundMathPortion(value, item);
                parts[name] = part;
            }
            return parts;
        }

        private static decimal RefundMathPortion(decimal value, ObjectValues item)
        {
            return SaleReceipt.RefundMath.Portion(value, item.RefundPart, item.RefundWhole);
        }

        private static DataTable LoadRows(SqlCommand sqlCommand, string sql, object id)
        {
            DataTable table = new DataTable();
            sqlCommand.Parameters.Clear();
            sqlCommand.CommandText = sql;
            sqlCommand.Parameters.AddWithValue("@id", id ?? DBNull.Value);
            using (SqlDataReader reader = sqlCommand.ExecuteReader())
                table.Load(reader);
            sqlCommand.Parameters.Clear();
            return table;
        }

        private static void ExecuteLogged(SqlCommand sqlCommand, string sql, params SqlParameter[] parameters)
        {
            BLogicLogger.Error($"Run Script for {sqlCommand.Connection.Database} : {sql} [{string.Join(", ", parameters.Select(p => p.ParameterName + "=" + p.Value))}]");
            sqlCommand.Parameters.Clear();
            sqlCommand.CommandText = sql;
            sqlCommand.Parameters.AddRange(parameters);
            sqlCommand.ExecuteNonQuery();
            AuditLog.Statement(sqlCommand.Connection.Database, sql, parameters);
            sqlCommand.Parameters.Clear();
        }

        /// <summary>
        /// Inserts a copy of <paramref name="source"/> (a "select *" row) with some columns overridden.
        /// Identity, computed and rowversion columns are left to SQL Server; overrides for columns the
        /// table does not have are ignored, so older POS databases work too.
        /// </summary>
        private static void InsertCopy(SqlCommand sqlCommand, string table, DataRow source, IDictionary<string, object> overrides)
        {
            HashSet<string> skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            sqlCommand.Parameters.Clear();
            sqlCommand.CommandText = "select c.name from sys.columns c where c.object_id = OBJECT_ID(@t) " +
                "and (c.is_identity = 1 or c.is_computed = 1 or TYPE_NAME(c.system_type_id) = 'timestamp')";
            sqlCommand.Parameters.AddWithValue("@t", table);
            using (SqlDataReader reader = sqlCommand.ExecuteReader())
                while (reader.Read())
                    skip.Add(reader.GetString(0));
            sqlCommand.Parameters.Clear();

            Dictionary<string, object> values = new Dictionary<string, object>(overrides, StringComparer.OrdinalIgnoreCase);
            List<string> columns = new List<string>();
            List<string> names = new List<string>();
            List<SqlParameter> parameters = new List<SqlParameter>();
            foreach (DataColumn column in source.Table.Columns)
            {
                if (skip.Contains(column.ColumnName))
                    continue;

                object value = values.TryGetValue(column.ColumnName, out object v) ? ConvertForColumn(v, column.DataType) : source[column];
                SqlParameter parameter = new SqlParameter("@p" + parameters.Count, value ?? DBNull.Value);
                if (column.DataType == typeof(byte[]))
                    parameter.SqlDbType = SqlDbType.VarBinary;
                columns.Add("[" + column.ColumnName + "]");
                names.Add(parameter.ParameterName);
                parameters.Add(parameter);
            }

            ExecuteLogged(sqlCommand, $"insert into {table} ({string.Join(", ", columns)}) values ({string.Join(", ", names)})", parameters.ToArray());
        }

        private static object ConvertForColumn(object value, Type type)
        {
            if (value == null || value == DBNull.Value)
                return DBNull.Value;
            if (type == typeof(Guid))
                return value is Guid ? value : new Guid(value.ToString());
            if (type == typeof(string))
                return value is Guid g ? g.ToString() : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            return Convert.ChangeType(value, type, System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Adds an Open Price / Negative Price item (no tax) to a finished ticket and moves the chosen payment by the
        /// same amount. For a card payment the Merchant TransactionDetail follows and an open batch is recalculated.
        /// Everything (POS, Merchant, audit row) is one transaction; a deadlock or long lock wait rolls it back and
        /// runs it again.
        /// </summary>
        public void AddSpecialItem()
        {
            try
            {
                SqlSafety.RunWithRetry(AddSpecialItemOnce);
                IsSuccess = true;
            }
            catch (Exception ex) when (SqlSafety.IsBusy(ex))
            {
                ErrorMessage = SqlSafety.BusyMessage;
                BLogicLogger.Exception("AddSpecialItem gave up after retries", ex);
            }
            catch (Exception ex)
            {
                ErrorMessage = ex.Message;
                BLogicLogger.Exception("AddSpecialItem in ProcessForm", ex);
            }
            finally
            {
                AuditLog.EndCapture();
            }
        }

        private void AddSpecialItemOnce()
        {
            SpecialItemValues values = requestModel.specialItemValues;
            string merchantDb = "[" + Helper.Merchant_Name.Replace("]", "]]") + "]";

            using (SqlConnection pos = new SqlConnection(Helper.BLOGICPOS7_Connection))
            {
                pos.Open();
                SqlSafety.PrepareTransactionalSession(pos);
                using (SqlTransaction posTransaction = pos.BeginTransaction())
                using (SqlCommand posCommand = pos.CreateCommand())
                {
                    posCommand.Transaction = posTransaction;
                    AuditLog.BeginCapture();

                    DataTable dtReceipt = LoadRows(posCommand, "select * from SaleReceipts with (UPDLOCK, ROWLOCK) where SaleReceiptID = @id", values.SaleReceiptID);
                    DataTable dtItem = LoadRows(posCommand, "select * from Items where ItemID = @id", values.ItemID);
                    DataTable dtPayment = LoadRows(posCommand, "select * from SaleReceiptPaymentDetails with (UPDLOCK, ROWLOCK) where SaleReceiptPaymentDetailID = @id", values.SaleReceiptPaymentDetailID);
                    // An existing item line of the ticket is the template, so every POS column gets a sensible value.
                    DataTable dtTemplate = LoadRows(posCommand, "select top 1 * from SaleReceiptDetails where SaleReceiptID = @id and ISNULL(PriceInitial,'') in ('','P') " +
                        "order by case when Status = 2 then 1 else 0 end, Range", values.SaleReceiptID);

                    if (dtReceipt.Rows.Count == 0) throw new Exception("Ticket not found.");
                    if (dtItem.Rows.Count == 0) throw new Exception("Special item not found.");
                    if (dtPayment.Rows.Count == 0) throw new Exception("Payment not found.");
                    if (dtTemplate.Rows.Count == 0) throw new Exception("The ticket has no item line to copy from.");

                    DataRow receipt = dtReceipt.Rows[0];
                    DataRow payment = dtPayment.Rows[0];
                    decimal amount = values.Amount;
                    decimal newTendered = Utility.GetDecimalFromRow("AmountTendered", payment) + amount;
                    if (newTendered < 0)
                        throw new Exception("The payment amount cannot go below zero.");

                    // Card payment: read (and lock) the Merchant transaction before writing anything.
                    DataRow sale = null;
                    string cardTransactionID = Utility.GetStringFromRow("CreditCardTransactionID", payment);
                    if (Utility.GetIntFromRow("PaymentMethodID", payment) == 2 && !string.IsNullOrWhiteSpace(cardTransactionID))
                    {
                        DataTable dtTransaction = LoadRows(posCommand, $"select * from {merchantDb}.dbo.TransactionDetail with (UPDLOCK, ROWLOCK) where ID = @id", cardTransactionID);
                        sale = dtTransaction.Rows.Count > 0 ? dtTransaction.Rows[0] : null;
                    }
                    object before = new
                    {
                        Ticket = AuditLog.Pick(receipt, "SaleReceiptNumber", "TransactionStatusID", "TotalAmount", "PaidAmount", "TotalQuantity"),
                        Payment = AuditLog.Pick(payment, "SaleReceiptPaymentDetailID", "PaymentMethodID", "AmountTendered", "CreditCardTransactionID"),
                        CardTransaction = AuditLog.Pick(sale, "ID", "Number", "TranType", "Amount", "Total", "AuthorizeAmount", "TotalAmount", "BatchUnique", "BatchTotal"),
                    };

                    posCommand.Parameters.Clear();
                    posCommand.CommandText = "select ISNULL(MAX(Range), -1) from SaleReceiptDetails where SaleReceiptID = @id";
                    posCommand.Parameters.AddWithValue("@id", values.SaleReceiptID);
                    int nextRange = Convert.ToInt32(posCommand.ExecuteScalar()) + 1;
                    posCommand.Parameters.Clear();

                    DateTime now = DateTime.Now;
                    DataRow template = dtTemplate.Rows[0];
                    Dictionary<string, object> newLine = BuildSpecialItemLine(template, dtItem.Rows[0], values, nextRange, now);
                    InsertCopy(posCommand, "SaleReceiptDetails", template, newLine);

                    // Ticket totals
                    decimal newTotal = Utility.GetDecimalFromRow("TotalAmount", receipt) + amount;
                    List<SqlParameter> receiptParams = new List<SqlParameter>
                    {
                        new SqlParameter("@total", newTotal),
                        new SqlParameter("@paid", Utility.GetDecimalFromRow("PaidAmount", receipt) + amount),
                        new SqlParameter("@id", receipt["SaleReceiptID"]),
                    };
                    string receiptSet = "TotalAmount = @total, PaidAmount = @paid";
                    if (receipt.Table.Columns.Contains("TotalQuantity"))
                        receiptSet += ", TotalQuantity = ISNULL(TotalQuantity, 0) + 1";
                    if (receipt.Table.Columns.Contains("DetailSummary"))
                    {
                        string detailSummary = Utility.GetStringFromRow("DetailSummary", receipt);
                        string line = $"(1) {values.ItemName}";
                        receiptSet += ", DetailSummary = @summary";
                        receiptParams.Add(new SqlParameter("@summary", string.IsNullOrWhiteSpace(detailSummary) ? line : detailSummary + ", " + line));
                    }
                    if (receipt.Table.Columns.Contains("LastModifyDateTime"))
                    {
                        receiptSet += ", LastModifyDateTime = @now";
                        receiptParams.Add(new SqlParameter("@now", now));
                    }
                    ExecuteLogged(posCommand, $"update SaleReceipts set {receiptSet} where SaleReceiptID = @id", receiptParams.ToArray());

                    // Payment moves by the same amount
                    ExecuteLogged(posCommand, "update SaleReceiptPaymentDetails set AmountTendered = @a where SaleReceiptPaymentDetailID = @id",
                        new SqlParameter("@a", newTendered),
                        new SqlParameter("@id", payment["SaleReceiptPaymentDetailID"]));

                    // Card payment: the Merchant transaction follows (Sale and PreAuth alike), then its open batch
                    if (sale != null)
                    {
                        decimal oldAmount = Utility.GetDecimalFromRow("Amount", sale);
                        List<SqlParameter> tranParams = new List<SqlParameter>
                        {
                            new SqlParameter("@amount", oldAmount + amount),
                            new SqlParameter("@total", Utility.GetDecimalFromRow("Total", sale) + amount),
                            new SqlParameter("@id", sale["ID"]),
                        };
                        string tranSet = "Amount = @amount, Total = @total";
                        if (sale.Table.Columns.Contains("AuthorizeAmount") && Utility.GetDecimalFromRow("AuthorizeAmount", sale) == oldAmount)
                            tranSet += ", AuthorizeAmount = @amount";
                        if (sale.Table.Columns.Contains("TotalAmount"))
                        {
                            tranSet += ", TotalAmount = @ticketTotal";
                            tranParams.Add(new SqlParameter("@ticketTotal", newTotal));
                        }
                        ExecuteLogged(posCommand, $"update {merchantDb}.dbo.TransactionDetail with (ROWLOCK) set {tranSet} where ID = @id", tranParams.ToArray());

                        string batchUnique = Utility.GetStringFromRow("BatchUnique", sale);
                        if (!string.IsNullOrWhiteSpace(batchUnique))
                            RecalculateBatch(posCommand, merchantDb, batchUnique);
                    }

                    // Audit row, in the same transaction
                    DataRow saleAfter = sale == null ? null
                        : LoadRows(posCommand, $"select * from {merchantDb}.dbo.TransactionDetail where ID = @id", cardTransactionID).Rows.Cast<DataRow>().FirstOrDefault();
                    object after = new
                    {
                        Ticket = AuditLog.Pick(LoadRows(posCommand, "select * from SaleReceipts where SaleReceiptID = @id", values.SaleReceiptID).Rows[0],
                            "SaleReceiptNumber", "TransactionStatusID", "TotalAmount", "PaidAmount", "TotalQuantity"),
                        Payment = AuditLog.Pick(LoadRows(posCommand, "select * from SaleReceiptPaymentDetails where SaleReceiptPaymentDetailID = @id", values.SaleReceiptPaymentDetailID).Rows[0],
                            "SaleReceiptPaymentDetailID", "PaymentMethodID", "AmountTendered", "CreditCardTransactionID"),
                        CardTransaction = AuditLog.Pick(saleAfter, "ID", "Number", "TranType", "Amount", "Total", "AuthorizeAmount", "TotalAmount", "BatchUnique", "BatchTotal"),
                        NewLine = new { SaleReceiptDetailID = newLine["SaleReceiptDetailID"], Description = values.ItemName, ItemID = values.ItemID, Price = amount, Range = nextRange },
                    };
                    string summary = $"Added {values.ItemName} ({Utility.ConvertDecimalToMoneyString(amount)}, no tax); payment {payment["SaleReceiptPaymentDetailID"]} " +
                        $"{Utility.ConvertDecimalToMoneyString(Utility.GetDecimalFromRow("AmountTendered", payment))} -> {Utility.ConvertDecimalToMoneyString(newTendered)}" +
                        (sale != null ? $", card transaction {Utility.GetStringFromRow("Number", sale)}" : "");
                    AuditLog.Write(posCommand, "Add special item", receipt["SaleReceiptID"], receipt["SaleReceiptNumber"], summary, before, after, AuditLog.EndCapture());

                    posTransaction.Commit();
                }
            }
        }

        /// <summary>Column values for the new special-item line, overriding what is copied from the template line.</summary>
        private static Dictionary<string, object> BuildSpecialItemLine(DataRow template, DataRow item, SpecialItemValues values, int range, DateTime now)
        {
            Dictionary<string, object> line = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            Func<string, object> fromItem = name => item.Table.Columns.Contains(name) ? item[name] : DBNull.Value;

            // Nothing about discounts, commissions, weights or "price before X" carries over from the template line.
            foreach (DataColumn column in template.Table.Columns)
            {
                bool numeric = column.DataType == typeof(decimal) || column.DataType == typeof(double) || column.DataType == typeof(float)
                    || column.DataType == typeof(int) || column.DataType == typeof(short) || column.DataType == typeof(long) || column.DataType == typeof(byte);
                if (numeric && System.Text.RegularExpressions.Regex.IsMatch(column.ColumnName, "Discount|Commission|ServiceFee|Before|Redeem|Weight|MarkDown|OpenPriceValue",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    line[column.ColumnName] = 0;
            }

            line["SaleReceiptDetailID"] = Guid.NewGuid();
            line["ItemID"] = item["ItemID"];
            line["Description"] = values.ItemName;
            foreach (string name in new[] { "Description2", "Description3", "Comments", "ReasonComment", "Attribute", "Size", "RefSaleReceiptDetailID",
                "EBTPaid", "BulkID", "BulkGroupID", "MMID", "MMGroupID", "TPID", "DiscountCode", "CategoryDiscountType", "MMLeastExpensiveDiscountType" })
            {
                if (template.Table.Columns.Contains(name))
                    line[name] = template.Table.Columns[name].DataType == typeof(string) ? (object)"" : DBNull.Value;
            }
            line["DescriptionChinese"] = fromItem("DescriptionChinese");
            line["ShortDescription"] = fromItem("ShortDescription");
            line["Lookup_Code"] = fromItem("LookupCode");
            line["ItemUnitCost"] = fromItem("ItemCost");
            line["ItemGroupID"] = fromItem("ItemGroupID");
            line["EBTType"] = fromItem("EBTType");
            line["InventoryUpdatable"] = false;

            foreach (string name in new[] { "Quantity", "QtyPerItem", "FinalQuantity", "QuantityKDS" })
                line[name] = 1;
            line["QuantitySold"] = 0;

            foreach (string name in new[] { "Price", "RegularPrice", "DualPrice", "PriceCash", "PriceCC", "ExtendedPrice",
                "FinalTotalSales", "FinalGrossSales", "FinalNetSales", "FinalNetSalesTax" })
                line[name] = values.Amount;

            // Special items are added without tax; TaxCodeID stays as on the template, like the POS does for non-taxable lines.
            line["Taxable"] = false;
            line["TaxRate"] = 0;
            line["TaxAmount"] = 0;
            line["FinalTaxAmount"] = 0;

            line["GroupID"] = Guid.NewGuid().ToString();
            line["Range"] = range;
            line["KDSIDDetail"] = Guid.NewGuid();
            line["PriceInitial"] = DBNull.Value;
            line["ReturnCode"] = DBNull.Value;
            line["ModifierLevelID"] = DBNull.Value;
            line["ModifierType"] = "Normal";
            if (Utility.GetIntFromRow("Status", template) == 2)
                line["Status"] = 0;
            foreach (string name in new[] { "IsCompItem", "IsDeposit", "IsSplitItems", "IsModifierCombine", "IsOverwritePrintModifier", "MMIsApplyItem",
                "IsLockDiscount", "IsManualWeight" })
                line[name] = false;
            line["TPStatus"] = 0;
            line["HoldMinutes"] = 0;
            foreach (string name in new[] { "LastModifyTime", "OrderDateTime", "StampDateTime", "HoldDateTime", "KDSDoneDateTime", "COMPDateTime", "TPTime" })
                line[name] = now;

            return line;
        }

        public async Task UpdateServiceChargeBySaleReceiptID()
        {
            try
            {
                string sql = string.Empty;

                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();

                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;

                    // One transaction for the whole update (POS, Merchant, batch); every Dapper call below joins it.
                    SqlSafety.PrepareTransactionalSession(conn);
                    dapperTx = conn.BeginTransaction();
                    sqlCommand.Transaction = dapperTx;
                    AuditLog.BeginCapture();
                    string merchantDb = "[" + Helper.Merchant_Name.Replace("]", "]]") + "]";
                    object chargesBefore = ServiceChargeSnapshot(sqlCommand, merchantDb);

                    int _svcFeeType = 0;
                    decimal _svcFee = 0;
                    decimal _merchantFee = 0;
                    decimal _cashDiscount = 0;
                    int _dTaxIncludeInSVCFee = 0;
                    string _ApplyCustomFeeWhenPurchaseGiftCard = "1";
                    string _EnableDualPrice = "0";
                    decimal _DualPricePercent = 0;
                    string sqlEmployeePaidID = string.Empty;

                    sql = "select * from Configurations " +
                        " where ConfigurationName in ('CreditCardConfigValue.SVCFee', 'CreditCardConfigValue.SVCFeeType', 'CreditCardConfigValue.MerchantFee', 'CreditCardConfigValue.CashDiscount', " +
                        " 'CreditCardConfigValue.TaxIncludeInSVCFee','CreditCardConfigValue.ApplyCustomFeeWhenPurchaseGiftCard','CreditCardConfigValue.DualPricePercent','SystemConfigValue.EnableDualPrice')";

                    var configuratios = await conn.QueryAsync<Models.ConfigurationsEntity>(sql, null, dapperTx, 180, System.Data.CommandType.Text);

                    foreach (var item in configuratios)
                    {
                        string _name = item.ConfigurationName;
                        string _value = item.ConfigurationValue;

                        switch (_name)
                        {
                            case "CreditCardConfigValue.SVCFee":
                                _svcFee = Utility.GetDecimalFromObject(_value);
                                break;
                            case "CreditCardConfigValue.SVCFeeType":
                                _svcFeeType = Utility.GetIntFromObject(_value);
                                break;
                            case "CreditCardConfigValue.MerchantFee":
                                _merchantFee = Utility.GetDecimalFromObject(_value);
                                break;
                            case "CreditCardConfigValue.CashDiscount":
                                _cashDiscount = Utility.GetDecimalFromObject(_value);
                                break;
                            case "CreditCardConfigValue.TaxIncludeInSVCFee":
                                _dTaxIncludeInSVCFee = Utility.GetIntFromObject(_value);
                                break;
                            case "CreditCardConfigValue.ApplyCustomFeeWhenPurchaseGiftCard":
                                _ApplyCustomFeeWhenPurchaseGiftCard = Utility.GetStringFromObject(_value);
                                break;
                            case "SystemConfigValue.EnableDualPrice":
                                _EnableDualPrice = Utility.GetStringFromObject(_value);
                                break;
                            case "CreditCardConfigValue.DualPricePercent":
                                _DualPricePercent = Utility.GetDecimalFromObject(_value);
                                break;
                        }
                    }

                    await UpdateServiceChargesForSaleReceipts(conn, ServiceChargeType.SVCFee);
                    await UpdateServiceChargesForSaleReceipts(conn, ServiceChargeType.CashDiscount);
                    await UpdateServiceChargesForSaleReceipts(conn, ServiceChargeType.ManualServiceFee);
                    await UpdateServiceChargesForSaleReceipts(conn, ServiceChargeType.AreaServiceFee);
                    await UpdateServiceChargesForSaleReceipts(conn, ServiceChargeType.PartyServiceFee);
                    await UpdateServiceChargesForSaleReceipts(conn, ServiceChargeType.AutoServiceFee);

                    sql = $@"select * from SaleReceipts where SaleReceiptID = '{requestModel.serviceChargesValues.SaleReceiptID}'";
                    var saleEntity = await conn.QueryFirstOrDefaultAsync<SaleReceiptEntity>(sql, null, dapperTx, 180, System.Data.CommandType.Text);

                    sql = $@"select * from SaleReceiptPaymentDetails where SaleReceiptID = '{requestModel.serviceChargesValues.SaleReceiptID}'";
                    var paymentEntity = await conn.QueryFirstOrDefaultAsync<SaleReceiptPaymentDetailEntity>(sql, null, dapperTx, 180, System.Data.CommandType.Text);

                    int cashAdjust = 1;
                    if (_EnableDualPrice == "1" && _DualPricePercent > 0)
                    {
                        sql = $"select IsDualPrice from PaymentMethods where PaymentMethodID = '{paymentEntity.PaymentMethodID}'";
                        var tempResult = await conn.QueryFirstOrDefaultAsync<PaymentMethodEntity>(sql, null, dapperTx, 180, System.Data.CommandType.Text);
                        cashAdjust = tempResult.IsDualPrice ? 2 : 1;
                    }
                    else
                    {
                        sql = $"select CashAdjust from PaymentMethods where PaymentMethodID = '{paymentEntity.PaymentMethodID}'";
                        var tempResult = await conn.QueryFirstOrDefaultAsync<PaymentMethodEntity>(sql, null, dapperTx, 180, System.Data.CommandType.Text);
                        cashAdjust = tempResult.CashAdjust;
                    }

                    bool isApplyTaxCustomFee = false;
                    SaleReceipts_ReceiptInfo receiptInfo = null;
                    if (!string.IsNullOrWhiteSpace(saleEntity.ReceiptInfo))
                    {
                        receiptInfo = Utility.ParseJsonToReceiptInfo(saleEntity.ReceiptInfo);
                        if (receiptInfo != null)
                            isApplyTaxCustomFee = receiptInfo.IsApplyTaxForSVCFee;
                    }

                    if (saleEntity.SVCFeeTaxAmount != 0)
                        isApplyTaxCustomFee = true;

                    if (paymentEntity.PaymentMethodID == 2)
                    {
                        if (isApplyTaxCustomFee)
                        {
                            decimal dtaxsc = paymentEntity.ServiceFeeTaxAmount + paymentEntity.PartyServiceFeeTaxAmount + paymentEntity.AreaFeeTaxAmount + paymentEntity.AutoGratuityTaxAmount;
                            paymentEntity.SVCFeeForServiceCharge = Helper.CalculateSVCFee(paymentEntity.PaidServiceFee - dtaxsc, isApplyTaxCustomFee, saleEntity.SVCFeeTaxRate, paymentEntity.SVCFeeTaxAmount, _dTaxIncludeInSVCFee, _svcFee, _svcFeeType);
                            paymentEntity.SVCFeeForServiceFee = Helper.CalculateSVCFee(paymentEntity.ServiceFee - paymentEntity.ServiceFeeTaxAmount, isApplyTaxCustomFee, saleEntity.SVCFeeTaxRate, paymentEntity.SVCFeeTaxAmount, _dTaxIncludeInSVCFee, _svcFee, _svcFeeType);
                            paymentEntity.SVCFeeForPartyServiceFeeAmount = Helper.CalculateSVCFee(paymentEntity.PartyServiceFeeAmount - paymentEntity.PartyServiceFeeTaxAmount, isApplyTaxCustomFee, saleEntity.SVCFeeTaxRate, paymentEntity.SVCFeeTaxAmount, _dTaxIncludeInSVCFee, _svcFee, _svcFeeType);
                            paymentEntity.SVCFeeForAreaFeeAmount = Helper.CalculateSVCFee(paymentEntity.AreaFeeAmount - paymentEntity.AreaFeeTaxAmount, isApplyTaxCustomFee, saleEntity.SVCFeeTaxRate, paymentEntity.SVCFeeTaxAmount, _dTaxIncludeInSVCFee, _svcFee, _svcFeeType);
                            paymentEntity.SVCFeeForAutoGratuityAmount = Helper.CalculateSVCFee(paymentEntity.AutoGratuityAmount - paymentEntity.AutoGratuityTaxAmount, isApplyTaxCustomFee, saleEntity.SVCFeeTaxRate, paymentEntity.SVCFeeTaxAmount, _dTaxIncludeInSVCFee, _svcFee, _svcFeeType);

                            paymentEntity.MerchantFeeForServiceFee = Helper.CalculateMerchantFee((paymentEntity.ServiceFee - paymentEntity.ServiceFeeTaxAmount) + paymentEntity.SVCFeeForServiceFee, _merchantFee);
                            paymentEntity.MerchantFeeForAreaFeeAmount = Helper.CalculateMerchantFee((paymentEntity.AreaFeeAmount - paymentEntity.AreaFeeTaxAmount) + paymentEntity.SVCFeeForAreaFeeAmount, _merchantFee);
                            paymentEntity.MerchantFeeForPartyServiceFeeAmount = Helper.CalculateMerchantFee((paymentEntity.PartyServiceFeeAmount - paymentEntity.PartyServiceFeeTaxAmount) + paymentEntity.SVCFeeForPartyServiceFeeAmount, _merchantFee);
                            paymentEntity.MerchantFeeForAutoGratuityAmount = Helper.CalculateMerchantFee((paymentEntity.AutoGratuityAmount - paymentEntity.AutoGratuityTaxAmount) + paymentEntity.SVCFeeForAutoGratuityAmount, _merchantFee);
                        }
                        else
                        {
                            paymentEntity.SVCFeeForServiceCharge = Helper.CalculateSVCFee(paymentEntity.PaidServiceFee, false, 0, 0, _dTaxIncludeInSVCFee, _svcFee, _svcFeeType);
                            paymentEntity.SVCFeeForServiceFee = Helper.CalculateSVCFee(paymentEntity.ServiceFee, false, 0, 0, _dTaxIncludeInSVCFee, _svcFee, _svcFeeType);
                            paymentEntity.SVCFeeForPartyServiceFeeAmount = Helper.CalculateSVCFee(paymentEntity.PartyServiceFeeAmount, false, 0, 0, _dTaxIncludeInSVCFee, _svcFee, _svcFeeType);
                            paymentEntity.SVCFeeForAreaFeeAmount = Helper.CalculateSVCFee(paymentEntity.AreaFeeAmount, false, 0, 0, _dTaxIncludeInSVCFee, _svcFee, _svcFeeType);
                            paymentEntity.SVCFeeForAutoGratuityAmount = Helper.CalculateSVCFee(paymentEntity.AutoGratuityAmount, false, 0, 0, _dTaxIncludeInSVCFee, _svcFee, _svcFeeType);

                            paymentEntity.MerchantFeeForServiceFee = Helper.CalculateMerchantFee(paymentEntity.ServiceFee + paymentEntity.SVCFeeForServiceFee, _merchantFee);
                            paymentEntity.MerchantFeeForAreaFeeAmount = Helper.CalculateMerchantFee(paymentEntity.AreaFeeAmount + paymentEntity.SVCFeeForAreaFeeAmount, _merchantFee);
                            paymentEntity.MerchantFeeForPartyServiceFeeAmount = Helper.CalculateMerchantFee(paymentEntity.PartyServiceFeeAmount + paymentEntity.SVCFeeForPartyServiceFeeAmount, _merchantFee);
                            paymentEntity.MerchantFeeForAutoGratuityAmount = Helper.CalculateMerchantFee(paymentEntity.AutoGratuityAmount + paymentEntity.SVCFeeForAutoGratuityAmount, _merchantFee);
                        }
                    }
                    else
                    {
                        paymentEntity.SVCFeeForServiceCharge = 0;
                        paymentEntity.SVCFeeForServiceFee = 0;
                        paymentEntity.SVCFeeForPartyServiceFeeAmount = 0;
                        paymentEntity.SVCFeeForAreaFeeAmount = 0;
                        paymentEntity.SVCFeeForAutoGratuityAmount = 0;

                        paymentEntity.MerchantFeeForServiceFee = 0;
                        paymentEntity.MerchantFeeForAreaFeeAmount = 0;
                        paymentEntity.MerchantFeeForPartyServiceFeeAmount = 0;
                        paymentEntity.MerchantFeeForAutoGratuityAmount = 0;
                    }

                    if (paymentEntity.PaymentMethodID != 2 && paymentEntity.CashAdjust != 2)
                    {
                        paymentEntity.MerchantFee = 0;
                    }
                    else
                    {
                        paymentEntity.MerchantFee = Helper.CalculateMerchantFee(paymentEntity.AmountTendered + paymentEntity.SVCFeeAmount + paymentEntity.Gratuity, _merchantFee);
                    }

                    sql = $"update SaleReceiptPaymentDetails set " +
                        $"SVCFeeForAreaFeeAmount = '{paymentEntity.SVCFeeForAreaFeeAmount}', " +
                        $"MerchantFeeForAreaFeeAmount = '{paymentEntity.MerchantFeeForAreaFeeAmount}', " +
                        $"SVCFeeForAutoGratuityAmount = '{paymentEntity.SVCFeeForAutoGratuityAmount}', " +
                        $"MerchantFeeForAutoGratuityAmount = '{paymentEntity.MerchantFeeForAutoGratuityAmount}', " +
                        $"SVCFeeForPartyServiceFeeAmount = '{paymentEntity.SVCFeeForPartyServiceFeeAmount}', " +
                        $"MerchantFeeForPartyServiceFeeAmount = '{paymentEntity.MerchantFeeForPartyServiceFeeAmount}', " +
                        $"MerchantFeeForServiceFee = '{paymentEntity.MerchantFeeForServiceFee}', " +
                        $"SVCFeeForServiceFee = '{paymentEntity.SVCFeeForServiceFee}', " +
                        $"SVCFeeForServiceCharge = '{paymentEntity.SVCFeeForServiceCharge}', " +
                        $"MerchantFee = '{paymentEntity.MerchantFee}' " +
                        $"where SaleReceiptPaymentDetailID = '{paymentEntity.SaleReceiptPaymentDetailID}';";

                    await RunQueryUpdateAsync(conn, sql);

                    if (!string.IsNullOrWhiteSpace(paymentEntity.CreditCardTransactionID))
                    {
                        sql = $@"select * from {Helper.Merchant_Name}.dbo.TransactionDetail where ID = '{paymentEntity.CreditCardTransactionID}'";
                        var transactionDetailEntity = await conn.QueryFirstOrDefaultAsync<TransactionDetailEntity>(sql, null, dapperTx, 180, System.Data.CommandType.Text);

                        if (transactionDetailEntity != null)
                        {
                            sql = $"update {Helper.Merchant_Name}.dbo.TransactionDetail set " +
                            $"Amount = '{paymentEntity.AmountTendered + paymentEntity.SVCFeeAmount}'," +
                            $"AuthorizeAmount = '{paymentEntity.AmountTendered + paymentEntity.SVCFeeAmount}'," +
                            $"Total = '{paymentEntity.AmountTendered + paymentEntity.SVCFeeAmount + paymentEntity.Gratuity}'," +
                            $"SVCFee = '{paymentEntity.SVCFeeAmount}'," +
                            $"MerchantFee = '{paymentEntity.MerchantFee}'," +
                            $"TaxAmount = '{saleEntity.TaxAmount}'," +
                            $"TotalAmount = '{saleEntity.TotalAmount}'" +
                            $"where ID = '{paymentEntity.CreditCardTransactionID}'";

                            await RunQueryUpdateAsync(conn, sql);

                            if (!string.IsNullOrWhiteSpace(transactionDetailEntity.BatchUnique))
                                RecalculateBatch(sqlCommand, merchantDb, transactionDetailEntity.BatchUnique);
                        }

                    }

                    AuditLog.Write(sqlCommand, AuditLog.ActionName("UpdateServiceChargeBySaleReceiptID"), requestModel.serviceChargesValues.SaleReceiptID, saleEntity.SaleReceiptNumber,
                        $"Service charges updated on ticket #{saleEntity.SaleReceiptNumber}: total {Utility.ConvertDecimalToMoneyString(saleEntity.TotalAmount)}",
                        chargesBefore, ServiceChargeSnapshot(sqlCommand, merchantDb), AuditLog.EndCapture());
                    dapperTx.Commit();
                }

                IsSuccess = true;

            }
            catch (Exception ex)
            {
                ErrorMessage = SqlSafety.IsBusy(ex) ? SqlSafety.BusyMessage : $"Updating the service charges failed, nothing was changed.{Environment.NewLine}{ex.Message}";
                BLogicLogger.Exception("UpdateServiceChargeBySaleReceiptID in ProcessFormAsync", ex);
            }
            finally
            {
                dapperTx?.Dispose(); // rolls back when not committed
                dapperTx = null;
                AuditLog.EndCapture();
            }
        }

        public void CalculateCustomFeeForServiceCharge(SaleReceiptPaymentDetailEntity oPaymentDetail, SaleReceiptEntity oReceipt, bool isApplyTaxCustomFee, int cashAdjust, decimal _svcFee,
            decimal _cashDiscount, decimal _merchantFee, int _svcFeeType, string _ApplyCustomFeeWhenPurchaseGiftCard, int _dTaxIncludeInSVCFee)
        {
            if (oPaymentDetail.PaymentMethodID == 2 || cashAdjust == 2 || (_svcFee > 0 && _cashDiscount == 0 && oPaymentDetail.PaymentMethodID != -1 && oPaymentDetail.PaymentMethodID != -2 && oPaymentDetail.PaymentMethodID != -3))
            {
                if (oPaymentDetail.PaidServiceFee == 0 || oPaymentDetail.SVCFeeAmount == 0 || (oPaymentDetail.PaymentMethodID == 3 && _ApplyCustomFeeWhenPurchaseGiftCard != "1"))
                {
                    oPaymentDetail.SVCFeeForServiceCharge = oPaymentDetail.SVCFeeForServiceFee = oPaymentDetail.SVCFeeForPartyServiceFeeAmount = oPaymentDetail.SVCFeeForAreaFeeAmount = oPaymentDetail.SVCFeeForAutoGratuityAmount = 0;
                }
                else if (isApplyTaxCustomFee) // Apply tax custom fee
                {
                    decimal taxsc = oPaymentDetail.AutoGratuityTaxAmount + oPaymentDetail.AreaFeeTaxAmount + oPaymentDetail.PartyServiceFeeTaxAmount + oPaymentDetail.ServiceFeeTaxAmount;
                    oPaymentDetail.SVCFeeForAutoGratuityAmount = Helper.CalculateSVCFee(oPaymentDetail.AutoGratuityAmount - oPaymentDetail.AutoGratuityTaxAmount, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee, isApplyTaxCustomFee, oReceipt.SVCFeeTaxRate, oPaymentDetail.SVCFeeTaxAmount);
                    oPaymentDetail.SVCFeeForAreaFeeAmount = Helper.CalculateSVCFee(oPaymentDetail.AreaFeeAmount - oPaymentDetail.AreaFeeTaxAmount, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee, isApplyTaxCustomFee, oReceipt.SVCFeeTaxRate, oPaymentDetail.SVCFeeTaxAmount);
                    oPaymentDetail.SVCFeeForPartyServiceFeeAmount = Helper.CalculateSVCFee(oPaymentDetail.PartyServiceFeeAmount - oPaymentDetail.PartyServiceFeeTaxAmount, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee, isApplyTaxCustomFee, oReceipt.SVCFeeTaxRate, oPaymentDetail.SVCFeeTaxAmount);
                    oPaymentDetail.SVCFeeForServiceFee = Helper.CalculateSVCFee(oPaymentDetail.ServiceFee - oPaymentDetail.ServiceFeeTaxAmount, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee, isApplyTaxCustomFee, oReceipt.SVCFeeTaxRate, oPaymentDetail.SVCFeeTaxAmount);
                    oPaymentDetail.SVCFeeForServiceCharge = Helper.CalculateSVCFee(oPaymentDetail.PaidServiceFee - taxsc, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee, isApplyTaxCustomFee, oReceipt.SVCFeeTaxRate, oPaymentDetail.SVCFeeTaxAmount);
                }
                else
                {
                    oPaymentDetail.SVCFeeForServiceCharge = Helper.CalculateSVCFee(oPaymentDetail.PaidServiceFee, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee);
                    oPaymentDetail.SVCFeeForServiceFee = Helper.CalculateSVCFee(oPaymentDetail.ServiceFee, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee);
                    oPaymentDetail.SVCFeeForPartyServiceFeeAmount = Helper.CalculateSVCFee(oPaymentDetail.PartyServiceFeeAmount, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee);
                    oPaymentDetail.SVCFeeForAreaFeeAmount = Helper.CalculateSVCFee(oPaymentDetail.AreaFeeAmount, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee);
                    oPaymentDetail.SVCFeeForAutoGratuityAmount = Helper.CalculateSVCFee(oPaymentDetail.AutoGratuityAmount, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee);
                }

                #region Compare Custom Fee For Service Charge
                decimal tempTotalSVCFee = oPaymentDetail.SVCFeeForServiceFee + oPaymentDetail.SVCFeeForPartyServiceFeeAmount +
                    oPaymentDetail.SVCFeeForAreaFeeAmount + oPaymentDetail.SVCFeeForAutoGratuityAmount;

                if (oPaymentDetail.SVCFeeForServiceCharge != tempTotalSVCFee)
                {
                    decimal tempVal = tempTotalSVCFee - oPaymentDetail.SVCFeeForServiceCharge;

                    if (oPaymentDetail.SVCFeeForPartyServiceFeeAmount > 0 && tempVal != 0)
                    {
                        oPaymentDetail.SVCFeeForPartyServiceFeeAmount -= tempVal;
                        tempVal = 0;
                    }
                    else if (oPaymentDetail.SVCFeeForAreaFeeAmount > 0 && tempVal != 0)
                    {
                        oPaymentDetail.SVCFeeForAreaFeeAmount -= tempVal;
                        tempVal = 0;
                    }
                    else if (oPaymentDetail.SVCFeeForServiceFee > 0 && tempVal != 0)
                    {
                        oPaymentDetail.SVCFeeForServiceFee -= tempVal;
                        tempVal = 0;
                    }
                    else if (oPaymentDetail.SVCFeeForAutoGratuityAmount > 0 && tempVal != 0)
                    {
                        oPaymentDetail.SVCFeeForAutoGratuityAmount -= tempVal;
                        tempVal = 0;
                    }
                }

                #endregion

                if (oPaymentDetail.PaymentMethodID == 1 || (cashAdjust != 2 && _svcFee > 0 && _cashDiscount == 0)) // Cash
                {
                    oPaymentDetail.MerchantFeeForServiceFee = oPaymentDetail.MerchantFeeForAreaFeeAmount = oPaymentDetail.MerchantFeeForPartyServiceFeeAmount = oPaymentDetail.MerchantFeeForAutoGratuityAmount = 0;
                }
                else
                {
                    decimal tempMerchantFeeForServiceCharge = 0;
                    if (isApplyTaxCustomFee) // Apply tax custom fee
                    {
                        decimal taxsc = oPaymentDetail.AutoGratuityTaxAmount + oPaymentDetail.AreaFeeTaxAmount + oPaymentDetail.PartyServiceFeeTaxAmount + oPaymentDetail.ServiceFeeTaxAmount;
                        tempMerchantFeeForServiceCharge = Helper.CalculateMerchantFee((oPaymentDetail.PaidServiceFee - taxsc) + oPaymentDetail.SVCFeeForServiceCharge, _merchantFee);

                        oPaymentDetail.MerchantFeeForServiceFee = Helper.CalculateMerchantFee((oPaymentDetail.ServiceFee - oPaymentDetail.ServiceFeeTaxAmount) + oPaymentDetail.SVCFeeForServiceFee, _merchantFee);
                        oPaymentDetail.MerchantFeeForAreaFeeAmount = Helper.CalculateMerchantFee((oPaymentDetail.AreaFeeAmount - oPaymentDetail.AreaFeeTaxAmount) + oPaymentDetail.SVCFeeForAreaFeeAmount, _merchantFee);
                        oPaymentDetail.MerchantFeeForPartyServiceFeeAmount = Helper.CalculateMerchantFee((oPaymentDetail.PartyServiceFeeAmount - oPaymentDetail.PartyServiceFeeTaxAmount) + oPaymentDetail.SVCFeeForPartyServiceFeeAmount, _merchantFee);
                        oPaymentDetail.MerchantFeeForAutoGratuityAmount = Helper.CalculateMerchantFee((oPaymentDetail.AutoGratuityAmount - oPaymentDetail.AutoGratuityTaxAmount) + oPaymentDetail.SVCFeeForAutoGratuityAmount, _merchantFee);
                    }
                    else
                    {
                        tempMerchantFeeForServiceCharge = Helper.CalculateMerchantFee(oPaymentDetail.PaidServiceFee + oPaymentDetail.SVCFeeForServiceCharge, _merchantFee);

                        oPaymentDetail.MerchantFeeForServiceFee = Helper.CalculateMerchantFee(oPaymentDetail.ServiceFee + oPaymentDetail.SVCFeeForServiceFee, _merchantFee);
                        oPaymentDetail.MerchantFeeForAreaFeeAmount = Helper.CalculateMerchantFee(oPaymentDetail.AreaFeeAmount + oPaymentDetail.SVCFeeForAreaFeeAmount, _merchantFee);
                        oPaymentDetail.MerchantFeeForPartyServiceFeeAmount = Helper.CalculateMerchantFee(oPaymentDetail.PartyServiceFeeAmount + oPaymentDetail.SVCFeeForPartyServiceFeeAmount, _merchantFee);
                        oPaymentDetail.MerchantFeeForAutoGratuityAmount = Helper.CalculateMerchantFee(oPaymentDetail.AutoGratuityAmount + oPaymentDetail.SVCFeeForAutoGratuityAmount, _merchantFee);
                    }

                    #region Compare Merchant Fee For Service Charge

                    decimal tempTotalMerchantFee = oPaymentDetail.MerchantFeeForServiceFee + oPaymentDetail.MerchantFeeForAreaFeeAmount +
                    oPaymentDetail.MerchantFeeForPartyServiceFeeAmount + oPaymentDetail.MerchantFeeForAutoGratuityAmount;

                    if (tempMerchantFeeForServiceCharge != tempTotalMerchantFee)
                    {
                        decimal tempVal = tempTotalMerchantFee - tempMerchantFeeForServiceCharge;

                        if (oPaymentDetail.MerchantFeeForPartyServiceFeeAmount > 0 && tempVal != 0)
                        {
                            oPaymentDetail.MerchantFeeForPartyServiceFeeAmount -= tempVal;
                            tempVal = 0;
                        }
                        else if (oPaymentDetail.MerchantFeeForAreaFeeAmount > 0 && tempVal != 0)
                        {
                            oPaymentDetail.MerchantFeeForAreaFeeAmount -= tempVal;
                            tempVal = 0;
                        }
                        else if (oPaymentDetail.MerchantFeeForServiceFee > 0 && tempVal != 0)
                        {
                            oPaymentDetail.MerchantFeeForServiceFee -= tempVal;
                            tempVal = 0;
                        }
                        else if (oPaymentDetail.MerchantFeeForAutoGratuityAmount > 0 && tempVal != 0)
                        {
                            oPaymentDetail.MerchantFeeForAutoGratuityAmount -= tempVal;
                            tempVal = 0;
                        }
                    }

                    #endregion
                }

                if (!string.IsNullOrWhiteSpace(oReceipt.ReceiptInfo))
                {
                    var tempModel = Utility.ParseJsonToReceiptInfo(oReceipt.ReceiptInfo);
                    if (tempModel.RemoveSVCFeeAndCashDiscount)
                    {
                        oPaymentDetail.SVCFeeForServiceCharge = 0;
                        oPaymentDetail.SVCFeeForServiceFee = 0;
                        oPaymentDetail.SVCFeeForPartyServiceFeeAmount = 0;
                        oPaymentDetail.SVCFeeForAreaFeeAmount = 0;
                        oPaymentDetail.SVCFeeForAutoGratuityAmount = 0;
                    }
                }
            }
            else
            {
                if (oPaymentDetail.PaymentMethodID == -2 || oPaymentDetail.PaymentMethodID == -3)
                {
                    decimal tempMerchantFeeForServiceCharge = 0;
                    if (isApplyTaxCustomFee)
                    {
                        decimal taxsc = oPaymentDetail.AutoGratuityTaxAmount + oPaymentDetail.AreaFeeTaxAmount + oPaymentDetail.PartyServiceFeeTaxAmount + oPaymentDetail.ServiceFeeTaxAmount;
                        tempMerchantFeeForServiceCharge = Helper.CalculateMerchantFee(oPaymentDetail.PaidServiceFee - taxsc, _merchantFee);
                        oPaymentDetail.MerchantFeeForServiceFee = Helper.CalculateMerchantFee(oPaymentDetail.ServiceFee - oPaymentDetail.ServiceFeeTaxAmount, _merchantFee);
                        oPaymentDetail.MerchantFeeForAreaFeeAmount = Helper.CalculateMerchantFee(oPaymentDetail.AreaFeeAmount - oPaymentDetail.AreaFeeTaxAmount, _merchantFee);
                        oPaymentDetail.MerchantFeeForPartyServiceFeeAmount = Helper.CalculateMerchantFee(oPaymentDetail.PartyServiceFeeAmount - oPaymentDetail.PartyServiceFeeTaxAmount, _merchantFee);
                        oPaymentDetail.MerchantFeeForAutoGratuityAmount = Helper.CalculateMerchantFee(oPaymentDetail.AutoGratuityAmount - oPaymentDetail.AutoGratuityTaxAmount, _merchantFee);
                    }
                    else
                    {
                        tempMerchantFeeForServiceCharge = Helper.CalculateMerchantFee(oPaymentDetail.PaidServiceFee, _merchantFee);
                        oPaymentDetail.MerchantFeeForServiceFee = Helper.CalculateMerchantFee(oPaymentDetail.ServiceFee, _merchantFee);
                        oPaymentDetail.MerchantFeeForAreaFeeAmount = Helper.CalculateMerchantFee(oPaymentDetail.AreaFeeAmount, _merchantFee);
                        oPaymentDetail.MerchantFeeForPartyServiceFeeAmount = Helper.CalculateMerchantFee(oPaymentDetail.PartyServiceFeeAmount, _merchantFee);
                        oPaymentDetail.MerchantFeeForAutoGratuityAmount = Helper.CalculateMerchantFee(oPaymentDetail.AutoGratuityAmount, _merchantFee);
                    }

                    #region Compare Merchant Fee For Service Charge

                    decimal tempTotalMerchantFee = oPaymentDetail.MerchantFeeForServiceFee + oPaymentDetail.MerchantFeeForAreaFeeAmount +
                    oPaymentDetail.MerchantFeeForPartyServiceFeeAmount + oPaymentDetail.MerchantFeeForAutoGratuityAmount;

                    if (tempMerchantFeeForServiceCharge != tempTotalMerchantFee)
                    {
                        decimal tempVal = tempTotalMerchantFee - tempMerchantFeeForServiceCharge;
                        if (oPaymentDetail.MerchantFeeForPartyServiceFeeAmount > 0 && tempVal != 0)
                        {
                            oPaymentDetail.MerchantFeeForPartyServiceFeeAmount -= tempVal;
                            tempVal = 0;
                        }
                        else if (oPaymentDetail.MerchantFeeForAreaFeeAmount > 0 && tempVal != 0)
                        {
                            oPaymentDetail.MerchantFeeForAreaFeeAmount -= tempVal;
                            tempVal = 0;
                        }
                        else if (oPaymentDetail.MerchantFeeForServiceFee > 0 && tempVal != 0)
                        {
                            oPaymentDetail.MerchantFeeForServiceFee -= tempVal;
                            tempVal = 0;
                        }
                        else if (oPaymentDetail.MerchantFeeForAutoGratuityAmount > 0 && tempVal != 0)
                        {
                            oPaymentDetail.MerchantFeeForAutoGratuityAmount -= tempVal;
                            tempVal = 0;
                        }
                    }

                    #endregion
                }
                else
                {
                    oPaymentDetail.MerchantFeeForServiceFee = 0;
                    oPaymentDetail.MerchantFeeForAreaFeeAmount = 0;
                    oPaymentDetail.MerchantFeeForPartyServiceFeeAmount = 0;
                    oPaymentDetail.MerchantFeeForAutoGratuityAmount = 0;
                }
            }
        }

        private DataTable ProcessQueryDatatable(SqlCommand sqlCommand, string sql, string tableName)
        {
            DataTable dtReturn = new DataTable(tableName);
            sqlCommand.CommandText = sql;
            sqlCommand.CommandType = CommandType.Text;
            var reader = sqlCommand.ExecuteReader();
            dtReturn.Load(reader);
            reader.Close();

            return dtReturn;
        }

        private async Task RunQueryUpdateAsync(SqlConnection conn, string sql, object parameters = null)
        {
            try
            {
                BLogicLogger.Error($"Run Script for {conn.Database} : {sql}");
                var result = await conn.ExecuteAsync(SqlSafety.LowPriority + sql, parameters, dapperTx, 180, System.Data.CommandType.Text);

                if (result < 0)
                {
                    ErrorMessage = $"Something went wrong while run script update.{Environment.NewLine}Please try contact TruongDS.";
                    BLogicLogger.Exception("RunQueryUpdateAsync in ProcessForm", null, new System.Collections.Generic.List<object>() { sql, parameters });
                }
                else
                {
                    AuditLog.Statement(conn.Database, sql + AuditLog.DapperParams(parameters), null, AuditAction(), AuditSaleReceiptID());
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("RunQueryUpdateAsync in ProcessForm", ex, new List<object>() { sql, parameters });
                if (dapperTx != null)
                    throw; // inside a transaction a failed statement must stop (and roll back) the whole action
            }

        }

        private async Task UpdateServiceChargesForSaleReceipts(SqlConnection conn, ServiceChargeType serviceChargeType)
        {
            string sql = $@"select * from SaleReceipts where SaleReceiptID = '{requestModel.serviceChargesValues.SaleReceiptID}'";
            var saleReceiptEntity = await conn.QueryFirstOrDefaultAsync<SaleReceiptEntity>(sql, null, dapperTx, 180, System.Data.CommandType.Text);

            sql = $@"select * from SaleReceiptPaymentDetails where SaleReceiptID = '{requestModel.serviceChargesValues.SaleReceiptID}'";
            var saleReceiptPaymentDetailEntity = await conn.QueryFirstOrDefaultAsync<SaleReceiptPaymentDetailEntity>(sql, null, dapperTx, 180, System.Data.CommandType.Text);

            decimal new_ServiceChargeAmount = 0;
            decimal new_ServiceChargeTaxAmount = 0;

            decimal balance_ServiceChargeAmount = 0;
            decimal balance_ServiceChargeTaxAmount = 0;

            decimal new_TotalAmount_In_SaleReceipts = 0;
            decimal new_SalesOrderFee_In_SaleReceipts = 0;
            decimal new_ServiceChargeTaxAmount_In_SaleReceipts = 0;
            decimal new_TaxAmount_In_SaleReceipts = 0;

            decimal new_AmountTendered_In_SaleReceiptPaymentDetails = 0;
            decimal new_ServiceChargeAmount_InSaleReceiptPaymentDetails = 0;
            decimal new_ServiceChargeTaxAmount_InSaleReceiptPaymentDetails = 0;
            decimal new_PaidServiceFee_InSaleReceiptPaymentDetails = 0;

            switch (serviceChargeType)
            {
                case ServiceChargeType.AreaServiceFee:

                    //if (requestModel.serviceChargesValues.AreaFeeAmount == saleReceiptEntity.AreaFeeAmount && requestModel.serviceChargesValues.AreaFeeTaxAmount == saleReceiptEntity.AreaFeeTaxAmount)
                    //    return;

                    new_ServiceChargeAmount = requestModel.serviceChargesValues.AreaFeeAmount;
                    new_ServiceChargeTaxAmount = requestModel.serviceChargesValues.AreaFeeTaxAmount;

                    balance_ServiceChargeAmount = saleReceiptEntity.AreaFeeAmount - new_ServiceChargeAmount;
                    balance_ServiceChargeTaxAmount = saleReceiptEntity.AreaFeeTaxAmount - new_ServiceChargeTaxAmount;

                    new_TotalAmount_In_SaleReceipts = saleReceiptEntity.TotalAmount - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;
                    new_SalesOrderFee_In_SaleReceipts = saleReceiptEntity.SalesOrderFee - balance_ServiceChargeAmount;
                    new_ServiceChargeTaxAmount_In_SaleReceipts = saleReceiptEntity.ServiceChargeTaxAmount - balance_ServiceChargeTaxAmount;
                    new_TaxAmount_In_SaleReceipts = saleReceiptEntity.TaxAmount - balance_ServiceChargeTaxAmount;

                    new_PaidServiceFee_InSaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.PaidServiceFee - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;
                    new_ServiceChargeAmount_InSaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.AreaFeeAmount - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;
                    new_ServiceChargeTaxAmount_InSaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.AreaFeeTaxAmount - balance_ServiceChargeTaxAmount;
                    new_AmountTendered_In_SaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.AmountTendered - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;

                    break;
                case ServiceChargeType.AutoServiceFee:
                    new_ServiceChargeAmount = requestModel.serviceChargesValues.AutoGratuityAmount;
                    new_ServiceChargeTaxAmount = requestModel.serviceChargesValues.AutoGratuityTaxAmount;

                    balance_ServiceChargeAmount = saleReceiptEntity.AutoGratuityAmount - new_ServiceChargeAmount;
                    balance_ServiceChargeTaxAmount = saleReceiptEntity.AutoGratuityTaxAmount - new_ServiceChargeTaxAmount;

                    new_TotalAmount_In_SaleReceipts = saleReceiptEntity.TotalAmount - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;
                    new_SalesOrderFee_In_SaleReceipts = saleReceiptEntity.SalesOrderFee - balance_ServiceChargeAmount;
                    new_ServiceChargeTaxAmount_In_SaleReceipts = saleReceiptEntity.ServiceChargeTaxAmount - balance_ServiceChargeTaxAmount;
                    new_TaxAmount_In_SaleReceipts = saleReceiptEntity.TaxAmount - balance_ServiceChargeTaxAmount;

                    new_PaidServiceFee_InSaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.PaidServiceFee - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;
                    new_ServiceChargeAmount_InSaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.AutoGratuityAmount - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;
                    new_ServiceChargeTaxAmount_InSaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.AutoGratuityTaxAmount - balance_ServiceChargeTaxAmount;
                    new_AmountTendered_In_SaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.AmountTendered - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;

                    break;
                case ServiceChargeType.PartyServiceFee:
                    new_ServiceChargeAmount = requestModel.serviceChargesValues.PartyServiceFeeAmount;
                    new_ServiceChargeTaxAmount = requestModel.serviceChargesValues.PartyServiceFeeTaxAmount;

                    balance_ServiceChargeAmount = saleReceiptEntity.PartyServiceFeeAmount - new_ServiceChargeAmount;
                    balance_ServiceChargeTaxAmount = saleReceiptEntity.PartyServiceFeeTaxAmount - new_ServiceChargeTaxAmount;

                    new_TotalAmount_In_SaleReceipts = saleReceiptEntity.TotalAmount - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;
                    new_SalesOrderFee_In_SaleReceipts = saleReceiptEntity.SalesOrderFee - balance_ServiceChargeAmount;
                    new_ServiceChargeTaxAmount_In_SaleReceipts = saleReceiptEntity.ServiceChargeTaxAmount - balance_ServiceChargeTaxAmount;
                    new_TaxAmount_In_SaleReceipts = saleReceiptEntity.TaxAmount - balance_ServiceChargeTaxAmount;

                    new_PaidServiceFee_InSaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.PaidServiceFee - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;
                    new_ServiceChargeAmount_InSaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.PartyServiceFeeAmount - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;
                    new_ServiceChargeTaxAmount_InSaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.PartyServiceFeeTaxAmount - balance_ServiceChargeTaxAmount;
                    new_AmountTendered_In_SaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.AmountTendered - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;

                    break;
                case ServiceChargeType.ManualServiceFee:

                    //if (requestModel.serviceChargesValues.ServiceFee == saleReceiptEntity.ServiceFee && requestModel.serviceChargesValues.ServiceFeeTaxAmount == saleReceiptEntity.ServiceFeeTaxAmount)
                    //    return;

                    new_ServiceChargeAmount = requestModel.serviceChargesValues.ServiceFee;
                    new_ServiceChargeTaxAmount = requestModel.serviceChargesValues.ServiceFeeTaxAmount;

                    balance_ServiceChargeAmount = saleReceiptEntity.ServiceFee - new_ServiceChargeAmount;
                    balance_ServiceChargeTaxAmount = saleReceiptEntity.ServiceFeeTaxAmount - new_ServiceChargeTaxAmount;

                    new_TotalAmount_In_SaleReceipts = saleReceiptEntity.TotalAmount - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;
                    new_SalesOrderFee_In_SaleReceipts = saleReceiptEntity.SalesOrderFee - balance_ServiceChargeAmount;
                    new_ServiceChargeTaxAmount_In_SaleReceipts = saleReceiptEntity.ServiceChargeTaxAmount - balance_ServiceChargeTaxAmount;
                    new_TaxAmount_In_SaleReceipts = saleReceiptEntity.TaxAmount - balance_ServiceChargeTaxAmount;

                    new_PaidServiceFee_InSaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.PaidServiceFee - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;
                    new_ServiceChargeAmount_InSaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.ServiceFee - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;
                    new_ServiceChargeTaxAmount_InSaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.ServiceFeeTaxAmount - balance_ServiceChargeTaxAmount;
                    new_AmountTendered_In_SaleReceiptPaymentDetails = saleReceiptPaymentDetailEntity.AmountTendered - balance_ServiceChargeAmount - balance_ServiceChargeTaxAmount;

                    break;

                case ServiceChargeType.SVCFee:

                    //if (requestModel.serviceChargesValues.SVCFeePaidAmount == saleReceiptEntity.SVCFeePaidAmount &&
                    //    requestModel.serviceChargesValues.SVCFeeTaxPaidAmount == saleReceiptEntity.SVCFeeTaxPaidAmount)
                    //    return;

                    break;

                case ServiceChargeType.CashDiscount:

                    //if (requestModel.serviceChargesValues.CashDiscountPaidAmount == saleReceiptEntity.CashDiscountPaidAmount &&
                    //    requestModel.serviceChargesValues.CashDiscountTaxPaidAmount == saleReceiptEntity.CashDiscountTaxPaidAmount)
                    //    return;

                    break;

                default:
                    return;
            }

            switch (serviceChargeType)
            {
                case ServiceChargeType.AreaServiceFee:
                    //    sql = $"update SaleReceipts set " +
                    //        $"AreaFeeAmount = '{new_ServiceChargeAmount}', " +
                    //        $"TotalAmount = '{new_TotalAmount_In_SaleReceipts}', " +
                    //        $"PaidAmount = '{new_TotalAmount_In_SaleReceipts}', " +
                    //        $"SalesOrderFee = '{new_SalesOrderFee_In_SaleReceipts}', " +
                    //        $"TaxAmount = '{new_TaxAmount_In_SaleReceipts}' " +
                    //        $"where SaleReceiptID = '{saleReceiptEntity.SaleReceiptID}';";
                    //    await RunQueryUpdateAsync(conn, sql);

                    //    sql = $"update SaleReceiptPaymentDetails set " +
                    //        $"AmountTendered = '{new_AmountTendered_In_SaleReceiptPaymentDetails}', " +
                    //        $"PaidServiceFee = '{new_PaidServiceFee_InSaleReceiptPaymentDetails}', " +
                    //        $"AreaFeeAmount = '{new_ServiceChargeAmount_InSaleReceiptPaymentDetails}' " +
                    //        $"where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    //    await RunQueryUpdateAsync(conn, sql);

                    //    sql = $"update SaleReceipts set AreaFeeTaxAmount = '{new_ServiceChargeTaxAmount}', ServiceChargeTaxAmount = '{new_ServiceChargeTaxAmount_In_SaleReceipts}' where SaleReceiptID = '{saleReceiptEntity.SaleReceiptID}';";
                    //    await RunQueryUpdateAsync(conn, sql);

                    //    sql = $"update SaleReceiptPaymentDetails set AreaFeeTaxAmount = '{new_ServiceChargeTaxAmount_InSaleReceiptPaymentDetails}' where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    //    await RunQueryUpdateAsync(conn, sql);

                    //    if (saleReceiptEntity.SVCFeeTaxPaidAmount != 0)
                    //    {
                    //        sql = $"update SaleReceiptPaymentDetails set TaxAmountByPaymentModeTaxCustomFee = '{new_TaxAmount_In_SaleReceipts}' where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    //        await RunQueryUpdateAsync(conn, sql);
                    //    }

                    //    break;
                    //case ServiceChargeType.AutoServiceFee:
                    //    sql = $"update SaleReceipts set " +
                    //        $"AutoGratuityAmount = '{new_ServiceChargeAmount}', " +
                    //        $"TotalAmount = '{new_TotalAmount_In_SaleReceipts}', " +
                    //        $"PaidAmount = '{new_TotalAmount_In_SaleReceipts}', " +
                    //        $"SalesOrderFee = '{new_SalesOrderFee_In_SaleReceipts}', " +
                    //        $"TaxAmount = '{new_TaxAmount_In_SaleReceipts}' " +
                    //        $"where SaleReceiptID = '{saleReceiptEntity.SaleReceiptID}';";
                    //    await RunQueryUpdateAsync(conn, sql);

                    //    sql = $"update SaleReceiptPaymentDetails set " +
                    //        $"AmountTendered = '{new_AmountTendered_In_SaleReceiptPaymentDetails}', " +
                    //        $"PaidServiceFee = '{new_PaidServiceFee_InSaleReceiptPaymentDetails}', " +
                    //        $"AutoGratuityAmount = '{new_ServiceChargeAmount_InSaleReceiptPaymentDetails}' " +
                    //        $"where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    //    await RunQueryUpdateAsync(conn, sql);

                    //    sql = $"update SaleReceipts set AutoGratuityTaxAmount = '{new_ServiceChargeTaxAmount}', ServiceChargeTaxAmount = '{new_ServiceChargeTaxAmount_In_SaleReceipts}' where SaleReceiptID = '{saleReceiptEntity.SaleReceiptID}';";
                    //    await RunQueryUpdateAsync(conn, sql);

                    //    sql = $"update SaleReceiptPaymentDetails set AutoGratuityTaxAmount = '{new_ServiceChargeTaxAmount_InSaleReceiptPaymentDetails}' where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    //    await RunQueryUpdateAsync(conn, sql);

                    //    if (saleReceiptEntity.SVCFeeTaxPaidAmount != 0)
                    //    {
                    //        sql = $"update SaleReceiptPaymentDetails set TaxAmountByPaymentModeTaxCustomFee = '{new_TaxAmount_In_SaleReceipts}' where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    //        await RunQueryUpdateAsync(conn, sql);
                    //    }

                    break;
                case ServiceChargeType.PartyServiceFee:
                    sql = $"update SaleReceipts set " +
                        $"PartyServiceFeeAmount = '{new_ServiceChargeAmount}', " +
                        $"TotalAmount = '{new_TotalAmount_In_SaleReceipts}', " +
                        $"PaidAmount = '{new_TotalAmount_In_SaleReceipts}', " +
                        $"SalesOrderFee = '{new_SalesOrderFee_In_SaleReceipts}', " +
                        $"TaxAmount = '{new_TaxAmount_In_SaleReceipts}' " +
                        $"where SaleReceiptID = '{saleReceiptEntity.SaleReceiptID}';";
                    await RunQueryUpdateAsync(conn, sql);

                    sql = $"update SaleReceiptPaymentDetails set " +
                        $"AmountTendered = '{new_AmountTendered_In_SaleReceiptPaymentDetails}', " +
                        $"PaidServiceFee = '{new_PaidServiceFee_InSaleReceiptPaymentDetails}', " +
                        $"PartyServiceFeeAmount = '{new_ServiceChargeAmount_InSaleReceiptPaymentDetails}' " +
                        $"where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    await RunQueryUpdateAsync(conn, sql);

                    sql = $"update SaleReceipts set PartyServiceFeeTaxAmount = '{new_ServiceChargeTaxAmount}', ServiceChargeTaxAmount = '{new_ServiceChargeTaxAmount_In_SaleReceipts}' where SaleReceiptID = '{saleReceiptEntity.SaleReceiptID}';";
                    await RunQueryUpdateAsync(conn, sql);

                    sql = $"update SaleReceiptPaymentDetails set PartyServiceFeeTaxAmount = '{new_ServiceChargeTaxAmount_InSaleReceiptPaymentDetails}' where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    await RunQueryUpdateAsync(conn, sql);

                    if (saleReceiptEntity.SVCFeeTaxPaidAmount != 0)
                    {
                        sql = $"update SaleReceiptPaymentDetails set TaxAmountByPaymentModeTaxCustomFee = '{new_TaxAmount_In_SaleReceipts}' where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                        await RunQueryUpdateAsync(conn, sql);
                    }

                    break;
                case ServiceChargeType.ManualServiceFee:

                    //sql = $"update SaleReceipts set " +
                    //    $"ServiceFee = '{new_ServiceChargeAmount}', " +
                    //    $"TotalAmount = '{new_TotalAmount_In_SaleReceipts}', " +
                    //    $"PaidAmount = '{new_TotalAmount_In_SaleReceipts}', " +
                    //    $"SalesOrderFee = '{new_SalesOrderFee_In_SaleReceipts}', " +
                    //    $"TaxAmount = '{new_TaxAmount_In_SaleReceipts}' " +
                    //    $"where SaleReceiptID = '{saleReceiptEntity.SaleReceiptID}';";
                    //await RunQueryUpdateAsync(conn, sql);

                    //sql = $"update SaleReceiptPaymentDetails set " +
                    //    $"AmountTendered = '{new_AmountTendered_In_SaleReceiptPaymentDetails}', " +
                    //    $"PaidServiceFee = '{new_PaidServiceFee_InSaleReceiptPaymentDetails}', " +
                    //    $"ServiceFee = '{new_ServiceChargeAmount_InSaleReceiptPaymentDetails}' " +
                    //    $"where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    //await RunQueryUpdateAsync(conn, sql);

                    //sql = $"update SaleReceipts set ServiceFeeTaxAmount = '{new_ServiceChargeTaxAmount}', ServiceChargeTaxAmount = '{new_ServiceChargeTaxAmount_In_SaleReceipts}' where SaleReceiptID = '{saleReceiptEntity.SaleReceiptID}';";
                    //await RunQueryUpdateAsync(conn, sql);

                    //sql = $"update SaleReceiptPaymentDetails set ServiceFeeTaxAmount = '{new_ServiceChargeTaxAmount_InSaleReceiptPaymentDetails}' where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    //await RunQueryUpdateAsync(conn, sql);

                    //if (saleReceiptEntity.SVCFeeTaxPaidAmount != 0)
                    //{
                    //    sql = $"update SaleReceiptPaymentDetails set TaxAmountByPaymentModeTaxCustomFee = '{new_TaxAmount_In_SaleReceipts}' where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    //    await RunQueryUpdateAsync(conn, sql);
                    //}

                    break;

                case ServiceChargeType.SVCFee:

                    //sql = $"update SaleReceipts set " +
                    //    $"SVCFeeAmount = '{requestModel.serviceChargesValues.SVCFeePaidAmount + requestModel.serviceChargesValues.SVCFeeTaxPaidAmount}', " +
                    //    $"SVCFeePaidAmount = '{requestModel.serviceChargesValues.SVCFeePaidAmount + requestModel.serviceChargesValues.SVCFeeTaxPaidAmount}' " +
                    //    $"where SaleReceiptID = '{saleReceiptEntity.SaleReceiptID}';";
                    //await RunQueryUpdateAsync(conn, sql);

                    //sql = $"update SaleReceipts set " +
                    //    $"SVCFeeTaxAmount = '{requestModel.serviceChargesValues.SVCFeeTaxPaidAmount}', " +
                    //    $"SVCFeeTaxPaidAmount = '{requestModel.serviceChargesValues.SVCFeeTaxPaidAmount}' " +
                    //    $"where SaleReceiptID = '{saleReceiptEntity.SaleReceiptID}';";
                    //await RunQueryUpdateAsync(conn, sql);

                    //sql = $"update SaleReceiptPaymentDetails set " +
                    //    $"SVCFeeAmount = '{requestModel.serviceChargesValues.SVCFeePaidAmount + requestModel.serviceChargesValues.SVCFeeTaxPaidAmount}' " +
                    //    $"where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    //await RunQueryUpdateAsync(conn, sql);

                    //sql = $"update SaleReceiptPaymentDetails set " +
                    //    $"SVCFeeTaxAmount = '{requestModel.serviceChargesValues.SVCFeeTaxPaidAmount}' " +
                    //    $"where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    //await RunQueryUpdateAsync(conn, sql);

                    break;

                case ServiceChargeType.CashDiscount:

                    //sql = $"update SaleReceipts set " +
                    //    $"CashDiscountAmount = '{requestModel.serviceChargesValues.CashDiscountPaidAmount + requestModel.serviceChargesValues.CashDiscountTaxPaidAmount}', " +
                    //    $"CashDiscountPaidAmount = '{requestModel.serviceChargesValues.CashDiscountPaidAmount + requestModel.serviceChargesValues.CashDiscountTaxPaidAmount}' " +
                    //    $"where SaleReceiptID = '{saleReceiptEntity.SaleReceiptID}';";
                    //await RunQueryUpdateAsync(conn, sql);

                    //sql = $"update SaleReceipts set " +
                    //    $"CashDiscountTaxAmount = '{requestModel.serviceChargesValues.CashDiscountTaxPaidAmount}', " +
                    //    $"CashDiscountTaxPaidAmount = '{requestModel.serviceChargesValues.CashDiscountTaxPaidAmount}' " +
                    //    $"where SaleReceiptID = '{saleReceiptEntity.SaleReceiptID}';";
                    //await RunQueryUpdateAsync(conn, sql);

                    //sql = $"update SaleReceiptPaymentDetails set " +
                    //    $"CashDiscountAmount = '{requestModel.serviceChargesValues.CashDiscountPaidAmount + requestModel.serviceChargesValues.CashDiscountTaxPaidAmount}' " +
                    //    $"where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    //await RunQueryUpdateAsync(conn, sql);

                    //sql = $"update SaleReceiptPaymentDetails set " +
                    //    $"CashDiscountTaxAmount = '{requestModel.serviceChargesValues.CashDiscountTaxPaidAmount}' " +
                    //    $"where SaleReceiptPaymentDetailID = '{saleReceiptPaymentDetailEntity.SaleReceiptPaymentDetailID}';";
                    //await RunQueryUpdateAsync(conn, sql);

                    break;
            }
        }

        public async Task ViewShifts()
        {
            try
            {
                string sql = string.Empty;

                using (SqlCommand sqlCommand = new SqlCommand())
                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();

                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;

                    sql = $"select a.ShiftID,b.WorkstationName,a.OpeningTime,a.ClosingTime,a.OpeningAmount,a.ClosingAmount from Shift a " +
                        $" left join Workstations b on a.WorkstationID = b.WorkstationID " +
                        $" where a.OpeningAmount >= 0 and (OpeningTime between '{requestModel.StartDate}' and '{requestModel.EndDate}' or a.ClosingTime is null)" +
                        $" and ShiftID not in ('33333333-3333-3333-3333-333333333333','00000000-0000-0000-0000-000000000000') " +
                        $" and a.WorkstationID not in ('33333333-3333-3333-3333-333333333333','00000000-0000-0000-0000-000000000000','44444444-4444-4444-4444-444444444444')";

                    ProcessQueryDatatable(sqlCommand, sql, "Shifts");
                    DataTableReturn = ProcessQueryDatatable(sqlCommand, sql, "Shifts");
                }

                IsSuccess = true;

            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("UpdateServiceChargeBySaleReceiptID in ProcessFormAsync", ex);
            }
        }

        /// <summary>
        /// Update shift opening / closing amount and the shift's cash in / cash out entries (DropPayout: amount, reason of
        /// the same kind, note, recipient), in one transaction with its audit row. An entry that changed after the screen
        /// loaded it stops the save, so nothing typed on the POS meanwhile is overwritten.
        /// </summary>
        public async Task UpdateShift()
        {
            await Task.Run(() => RunTicketTransaction(AuditLog.ActionName("UpdateShift"), (sqlCommand, merchantDb) =>
            {
                Guid shiftGuid;
                if (!Guid.TryParse(requestModel.ShiftID, out shiftGuid))
                {
                    ErrorMessage = "Shift not found.";
                    return null;
                }
                DataTable shift = Query(sqlCommand, "select ShiftID, OpeningAmount, ClosingAmount, OpeningTime, ClosingTime, EmployeeStart, EmployeeEnd " +
                    $"from Shift with (UPDLOCK, ROWLOCK) where ShiftID = '{shiftGuid}'");
                if (shift.Rows.Count == 0)
                {
                    ErrorMessage = "Shift not found.";
                    return null;
                }

                DataRow before = shift.Rows[0];
                decimal oldOpening = Utility.GetDecimalFromRow("OpeningAmount", before);
                decimal oldClosing = Utility.GetDecimalFromRow("ClosingAmount", before);
                List<string> changes = new List<string>();

                if (oldOpening != requestModel.OpeningAmount || oldClosing != requestModel.ClosingAmount)
                {
                    RunQueryUpdate(sqlCommand, $"update Shift set OpeningAmount = '{requestModel.OpeningAmount}', ClosingAmount = '{requestModel.ClosingAmount}' where ShiftID = '{shiftGuid}'");
                    changes.Add($"opening {Utility.ConvertDecimalToMoneyString(oldOpening)} -> {Utility.ConvertDecimalToMoneyString(requestModel.OpeningAmount)}, " +
                        $"closing {Utility.ConvertDecimalToMoneyString(oldClosing)} -> {Utility.ConvertDecimalToMoneyString(requestModel.ClosingAmount)}");
                }

                List<object> cashBefore = new List<object>(), cashAfter = new List<object>();
                foreach (CashMoveEdit m in (requestModel.CashMoveEdits ?? new List<CashMoveEdit>()).Where(x => x.Changed))
                {
                    string what = $"{CashMoveEdit.TypeName(m.Type)} {m.DateCreated:MM/dd hh:mm tt}";
                    const string reload = " Nothing was saved; open the shift again.";

                    if (m.IsNew)
                    {
                        string problem = InsertCashMove(sqlCommand, before, m, what);
                        if (problem != null)
                        {
                            ErrorMessage = problem + " Nothing was saved.";
                            return null;
                        }
                        cashBefore.Add(null);
                        cashAfter.Add(new { m.DropPayoutID, m.Type, Amount = m.NewAmount, Reason = m.NewReason, PaidInOutDefineID = m.NewDefineID, Comment = m.NewComment, Recipient = m.NewRecipient, m.DateCreated, m.EmployeeID });
                        changes.Add($"added {CashMoveEdit.TypeName(m.Type)} {m.DateCreated:MM/dd hh:mm tt} {m.NewReason} {Utility.ConvertDecimalToMoneyString(m.NewAmount)}");
                        continue;
                    }

                    Guid id;
                    if (!Guid.TryParse(m.DropPayoutID, out id))
                    {
                        ErrorMessage = $"{what}: entry not found." + reload;
                        return null;
                    }
                    DataTable current = Query(sqlCommand, "select DropPayoutID, ShiftID, Type, Amount, Reason, PaidInOutDefineID, Comment, Recipient, DateCreated " +
                        $"from DropPayout with (UPDLOCK, ROWLOCK) where DropPayoutID = '{id}'");
                    if (current.Rows.Count != 1)
                    {
                        ErrorMessage = $"{what}: entry not found." + reload;
                        return null;
                    }

                    DataRow r = current.Rows[0];
                    bool unchanged = Guid.TryParse(Utility.GetStringFromRow("ShiftID", r), out Guid rowShift) && rowShift == shiftGuid
                        && Convert.ToInt16(r["Type"]) == m.Type
                        && Utility.GetDecimalFromRow("Amount", r) == m.OldAmount
                        && Utility.GetStringFromRow("Reason", r) == (m.OldReason ?? "")
                        && string.Equals(Utility.GetStringFromRow("PaidInOutDefineID", r), m.OldDefineID ?? "", StringComparison.OrdinalIgnoreCase)
                        && Utility.GetStringFromRow("Comment", r) == (m.OldComment ?? "")
                        && Utility.GetStringFromRow("Recipient", r) == (m.OldRecipient ?? "");
                    if (!unchanged)
                    {
                        ErrorMessage = $"{what} was changed on the POS after you opened this shift." + reload;
                        return null;
                    }
                    if (m.NewAmount <= 0)
                    {
                        ErrorMessage = $"{what}: the amount must be greater than $0.00." + reload;
                        return null;
                    }

                    List<string> sets = new List<string>(), parts = new List<string>();
                    List<SqlParameter> parameters = new List<SqlParameter>();
                    if (m.AmountChanged)
                    {
                        sets.Add("Amount = @Amount");
                        parameters.Add(new SqlParameter("@Amount", SqlDbType.Money) { Value = m.NewAmount });
                        parts.Add($"amount {Utility.ConvertDecimalToMoneyString(m.OldAmount)} -> {Utility.ConvertDecimalToMoneyString(m.NewAmount)}");
                    }
                    if (m.ReasonChanged)
                    {
                        string problem = CheckCashReason(sqlCommand, m, what);
                        if (problem != null)
                        {
                            ErrorMessage = problem + reload;
                            return null;
                        }
                        sets.Add("Reason = @Reason");
                        sets.Add("PaidInOutDefineID = @DefineID");
                        parameters.Add(new SqlParameter("@Reason", SqlDbType.NVarChar, 200) { Value = m.NewReason });
                        parameters.Add(new SqlParameter("@DefineID", SqlDbType.VarChar, 50) { Value = m.NewDefineID });
                        parts.Add($"reason {m.OldReason} -> {m.NewReason}");
                    }
                    if (m.CommentChanged)
                    {
                        sets.Add("Comment = @Comment");
                        parameters.Add(new SqlParameter("@Comment", SqlDbType.NVarChar, 200) { Value = m.NewComment ?? "" });
                        parts.Add("note changed");
                    }
                    if (m.RecipientChanged && m.Type == 2)
                    {
                        sets.Add("Recipient = @Recipient");
                        parameters.Add(new SqlParameter("@Recipient", SqlDbType.NVarChar, 50) { Value = m.NewRecipient ?? "" });
                        parts.Add("recipient changed");
                    }
                    if (sets.Count == 0)
                        continue;

                    sqlCommand.Parameters.Clear();
                    RunQueryUpdate(sqlCommand, $"update DropPayout set {string.Join(", ", sets)} where DropPayoutID = '{id}'", parameters.ToArray());
                    sqlCommand.Parameters.Clear();

                    cashBefore.Add(AuditLog.Pick(r, "DropPayoutID", "Type", "Amount", "Reason", "PaidInOutDefineID", "Comment", "Recipient", "DateCreated"));
                    cashAfter.Add(new { m.DropPayoutID, m.Type, Amount = m.NewAmount, Reason = m.NewReason, PaidInOutDefineID = m.NewDefineID, Comment = m.NewComment, Recipient = m.NewRecipient });
                    changes.Add($"{what}: {string.Join(", ", parts)}");
                }

                if (changes.Count == 0)
                {
                    ErrorMessage = "Nothing was changed.";
                    return null;
                }

                return new TxResult
                {
                    Summary = $"Shift {requestModel.ShiftID} ({Utility.GetDateTimeFromRow("OpeningTime", before):MM/dd/yyyy HH:mm}): " + string.Join("; ", changes),
                    Before = new { Shift = AuditLog.Pick(before, "ShiftID", "OpeningAmount", "ClosingAmount"), CashInOut = cashBefore },
                    After = new { Shift = new { requestModel.ShiftID, requestModel.OpeningAmount, requestModel.ClosingAmount }, CashInOut = cashAfter },
                };
            }));
        }

        /// <summary>
        /// Checks the entry's new reason is a PaidInOutDefine of its kind (Cash In: TransID 1, Cash Out: TransID 2) and
        /// takes its ID / Description as saved; returns why not, or null.
        /// </summary>
        private static string CheckCashReason(SqlCommand cmd, CashMoveEdit m, string what)
        {
            int transID = CashMoveEdit.ReasonTransID(m.Type);
            DataTable define = transID != 0 && Guid.TryParse(m.NewDefineID, out Guid defineID)
                ? Query(cmd, $"select convert(varchar(36), ID) as ID, TransID, Description from PaidInOutDefine where ID = '{defineID}'")
                : new DataTable();
            if (define.Rows.Count != 1 || Convert.ToInt32(define.Rows[0]["TransID"]) != transID)
                return $"{what}: pick a {CashMoveEdit.TypeName(m.Type)} reason.";
            m.NewDefineID = Utility.GetStringFromRow("ID", define.Rows[0]).ToUpperInvariant();
            m.NewReason = Utility.GetStringFromRow("Description", define.Rows[0]);
            return null;
        }

        /// <summary>
        /// Adds a cash in / cash out entry to the (locked) shift the way the POS saves one (MoneyFacade.DropMoney /
        /// PayoutMoney): Type 3 / 2, reason text + PaidInOutDefineID, note, recipient for cash out only. It is timed
        /// inside the shift and recorded under the employee picked on the screen. Returns why not, or null.
        /// </summary>
        private string InsertCashMove(SqlCommand cmd, DataRow shift, CashMoveEdit m, string what)
        {
            if (m.Type != 2 && m.Type != 3)
                return $"{what}: only cash in or cash out can be added.";
            if (m.NewAmount <= 0 || m.NewAmount > 999999.99m)
                return $"{what}: the amount must be greater than $0.00.";

            DateTime opened = Convert.ToDateTime(shift["OpeningTime"]); // full precision: an entry is never before it
            DateTime? closed = shift["ClosingTime"] == DBNull.Value ? (DateTime?)null : Convert.ToDateTime(shift["ClosingTime"]);
            DateTime openedMinute = opened.AddTicks(-(opened.Ticks % TimeSpan.TicksPerMinute));
            if (m.DateCreated < openedMinute || m.DateCreated > (closed ?? DateTime.Now.AddMinutes(1)))
                return $"{what}: the time must be within the shift ({opened:MM/dd/yy hh:mm tt} - {(closed.HasValue ? closed.Value.ToString("MM/dd/yy hh:mm tt") : "now")}).";
            if (m.DateCreated < opened)
                m.DateCreated = opened; // same minute as the opening: not before it

            string problem = CheckCashReason(cmd, m, what);
            if (problem != null)
                return problem;

            // The employee picked on the screen; without one, the employee who opened (or closed) the shift.
            int start = shift["EmployeeStart"] == DBNull.Value ? 0 : Convert.ToInt32(shift["EmployeeStart"]);
            int end = shift["EmployeeEnd"] == DBNull.Value ? 0 : Convert.ToInt32(shift["EmployeeEnd"]);
            DataTable employee = Query(cmd, $"select top 1 EmployeeID from Employees where EmployeeID in ({m.EmployeeID}, {start}, {end}) and EmployeeID > 0 " +
                $"order by case EmployeeID when {m.EmployeeID} then 0 when {start} then 1 else 2 end");
            if (employee.Rows.Count == 0)
                return $"{what}: pick the employee it is recorded under.";
            m.EmployeeID = Convert.ToInt32(employee.Rows[0]["EmployeeID"]);

            m.DropPayoutID = Guid.NewGuid().ToString().ToUpperInvariant();
            m.NewComment = m.NewComment ?? "";
            m.NewRecipient = m.Type == 2 ? (m.NewRecipient ?? "") : null;

            cmd.Parameters.Clear();
            RunQueryUpdate(cmd,
                "insert into DropPayout (DropPayoutID, ShiftID, EmployeeID, Amount, Reason, Type, Recipient, Comment, DateCreated, PaidInOutDefineID) " +
                "values (@ID, @ShiftID, @EmployeeID, @Amount, @Reason, @Type, @Recipient, @Comment, @DateCreated, @DefineID)",
                new[]
                {
                    new SqlParameter("@ID", SqlDbType.VarChar, 50) { Value = m.DropPayoutID },
                    new SqlParameter("@ShiftID", SqlDbType.VarChar, 50) { Value = Utility.GetStringFromRow("ShiftID", shift) },
                    new SqlParameter("@EmployeeID", SqlDbType.Int) { Value = m.EmployeeID },
                    new SqlParameter("@Amount", SqlDbType.Money) { Value = m.NewAmount },
                    new SqlParameter("@Reason", SqlDbType.NVarChar, 200) { Value = m.NewReason },
                    new SqlParameter("@Type", SqlDbType.SmallInt) { Value = m.Type },
                    new SqlParameter("@Recipient", SqlDbType.NVarChar, 50) { Value = (object)m.NewRecipient ?? DBNull.Value },
                    new SqlParameter("@Comment", SqlDbType.NVarChar, 200) { Value = m.NewComment },
                    new SqlParameter("@DateCreated", SqlDbType.DateTime) { Value = m.DateCreated },
                    new SqlParameter("@DefineID", SqlDbType.VarChar, 50) { Value = m.NewDefineID },
                });
            cmd.Parameters.Clear();
            return null;
        }

        private void ReCalculateServiceChargesInSaleReceiptPaymentDetails()
        {
            try
            {
                DataSet dsSaleReceipt = new DataSet();
                DataTable dtSaleReceipts = Helper.ProcessQuery(true, $"select * from SaleReceipts where SaleReceiptID = '{SaleReceiptID}'", "SaleReceipts");
                DataTable dtSaleReceiptDetails = Helper.ProcessQuery(true, $"select * from SaleReceiptDetails where SaleReceiptID = '{SaleReceiptID}'", "SaleReceiptDetails");
                DataTable dtSaleReceiptServiceChargeTaxDetails = Helper.ProcessQuery(true, $"select * from SaleReceiptServiceChargeTaxDetails where SaleReceiptID = '{SaleReceiptID}'", "SaleReceiptDetails");
                DataTable tbPaymentTable = Helper.ProcessQuery(true, $"select * from SaleReceiptPaymentDetails where SaleReceiptID = '{SaleReceiptID}'", "SaleReceiptPaymentDetails");

                dsSaleReceipt.Tables.Add(dtSaleReceipts);
                dsSaleReceipt.Tables.Add(dtSaleReceiptDetails);
                dsSaleReceipt.Tables.Add(dtSaleReceiptServiceChargeTaxDetails);

                var listSaleReceipts = Helper.ProcessQueryEntity<SaleReceiptEntity>(true, $"select * from SaleReceipts where SaleReceiptID = '{SaleReceiptID}'");
                if (listSaleReceipts == null || listSaleReceipts.Count() == 0)
                    return;
                SaleReceiptEntity oReceipt = listSaleReceipts.First();
                oReceipt.SaleReceiptPaymentList = new List<SaleReceiptPaymentDetailEntity>();

                foreach (DataRow dr in tbPaymentTable.Rows)
                {
                    oReceipt.SaleReceiptPaymentList.Add(new SaleReceiptPaymentDetailEntity()
                    {
                        SaleReceiptID = Utility.GetGuidFromRow("SaleReceiptID", dr),
                        SaleReceiptPaymentDetailID = Utility.GetLongFromRow("SaleReceiptPaymentDetailID", dr),
                    });
                }


                SaleReceiptPaymentDetailEntity srpdeGiftCardPayment;

                bool IsPayBySplitEvenly;
                decimal dTotalAmountTender = 0;
                decimal dTotalPaidServiceFee = 0;
                decimal dTotalServiceFee = 0;
                decimal dPartyServiceFeeAmount = 0;
                decimal dAreaFeeAmount = 0;
                decimal dServiceFee = 0;
                decimal dOpenTabAmount = 0;
                decimal dAutoGratuityAmount = 0;

                decimal dServiceFeeTaxAmount = 0;
                decimal dAreaFeeTaxAmount = 0;
                decimal dPartyServiceFeeTaxAmount = 0;
                decimal dAutoGratuityTaxAmount = 0;

                decimal tempPaidAmount = 0;




                bool isApplyTaxCustomFee = false;
                SaleReceipts_ReceiptInfo receiptInfo = null;
                if (!string.IsNullOrWhiteSpace(oReceipt.ReceiptInfo))
                {
                    receiptInfo = Utility.ParseJsonToReceiptInfo(oReceipt.ReceiptInfo);
                    if (receiptInfo != null)
                        isApplyTaxCustomFee = receiptInfo.IsApplyTaxForSVCFee;
                }

                if (oReceipt.SVCFeeTaxAmount != 0)
                    isApplyTaxCustomFee = true;

                decimal taxitem = oReceipt.TaxAmount - oReceipt.ServiceChargeTaxAmount;
                dTotalServiceFee = (decimal)oReceipt.SalesOrderFee;

                decimal tempAmount = oReceipt.TotalAmount + taxitem - oReceipt.TaxAmount;
                decimal dTotalAmountExcludeServiceFee = tempAmount - dTotalServiceFee;

                decimal dBaseAmount = 0;
                if (true)//dsSaleReceipt.Tables.Contains("dtIsPayBySplitEvently"))
                {
                    IsPayBySplitEvenly = true;
                    if (IsFinishSale(oReceipt))
                    {
                        tempAmount = oReceipt.TotalAmount + taxitem - oReceipt.TaxAmount;
                        dTotalAmountExcludeServiceFee = tempAmount - dTotalServiceFee;
                    }
                    else
                    {
                        if (true)//dsSaleReceipt.Tables.Contains("SaleReceiptDetails"))
                        {
                            var result = dtSaleReceiptDetails.AsEnumerable().Where(dr => Utility.GetStringFromObject(dr.Field<object>("Status")) != "2");
                            if (result != null)
                                dBaseAmount = result.Sum(dr => Utility.GetDecimalFromObject(dr.Field<object>("ExtendedPrice"))) + result.Sum(dr => Utility.GetDecimalFromObject(dr.Field<object>("TaxAmount")));

                            dTotalAmountExcludeServiceFee = dBaseAmount;
                        }
                        //tempAmount = oReceipt.TotalAmount + dTotalAmountTender;
                        //decimal stempAmountSC = tempAmount < dTotalServiceFee ? 0 : tempAmount - dTotalServiceFee;
                        //dTotalAmountExcludeServiceFee = tempAmount < dTotalServiceFee ? tempAmount : tempAmount - stempAmountSC;
                    }
                }

                bool isPreAuth = false;
                bool IsAutoGratuityAmount = false;
                bool IsPartyServiceFeeAmount = false;
                bool IsAreaFeeAmount = false;
                bool IsServiceFee = false;
                decimal tempTaxServiceCharge = 0;

                decimal dServiceFeeNew = Utility.GetDecimalFromObject(oReceipt.ServiceFee) + oReceipt.ExtraFeeAmount;
                decimal sServiceChargeTaxRate = Utility.GetDecimalFromObject(oReceipt.ServiceChargeTaxRate);

                int sCountRows = 0;
                //decimal m_TotalTaxServiceCharge = dServiceFeeTaxAmount + dAreaFeeTaxAmount + dPartyServiceFeeTaxAmount + dAutoGratuityTaxAmount;

                int _svcFeeType = 0;
                decimal _svcFee = 0;
                decimal _merchantFee = 0;
                decimal _cashDiscount = 0;
                int _dTaxIncludeInSVCFee = 0;
                string _ApplyCustomFeeWhenPurchaseGiftCard = "1";
                string _EnableDualPrice = "0";
                decimal _DualPricePercent = 0;
                string sqlEmployeePaidID = string.Empty;

                string sql = "select * from Configurations " +
                    " where ConfigurationName in ('CreditCardConfigValue.SVCFee', 'CreditCardConfigValue.SVCFeeType', 'CreditCardConfigValue.MerchantFee', 'CreditCardConfigValue.CashDiscount', " +
                    " 'CreditCardConfigValue.TaxIncludeInSVCFee','CreditCardConfigValue.ApplyCustomFeeWhenPurchaseGiftCard','CreditCardConfigValue.DualPricePercent','SystemConfigValue.EnableDualPrice')";
                var listConfig = Helper.ProcessQueryEntity<ConfigurationsEntity>(true, sql);

                foreach (var item in listConfig)
                {
                    ConfigurationsEntity entity = item as ConfigurationsEntity;
                    string _name = (item as ConfigurationsEntity).ConfigurationName;
                    switch (entity.ConfigurationName)
                    {
                        case "CreditCardConfigValue.SVCFee":
                            _svcFee = Utility.GetDecimalFromObject(entity.ConfigurationValue);
                            break;
                        case "CreditCardConfigValue.SVCFeeType":
                            _svcFeeType = Utility.GetIntFromObject(entity.ConfigurationValue);
                            break;
                        case "CreditCardConfigValue.MerchantFee":
                            _merchantFee = Utility.GetDecimalFromObject(entity.ConfigurationValue);
                            break;
                        case "CreditCardConfigValue.CashDiscount":
                            _cashDiscount = Utility.GetDecimalFromObject(entity.ConfigurationValue);
                            break;
                        case "CreditCardConfigValue.TaxIncludeInSVCFee":
                            _dTaxIncludeInSVCFee = Utility.GetIntFromObject(entity.ConfigurationValue);
                            break;
                        case "CreditCardConfigValue.ApplyCustomFeeWhenPurchaseGiftCard":
                            _ApplyCustomFeeWhenPurchaseGiftCard = Utility.GetStringFromObject(entity.ConfigurationValue);
                            break;
                        case "SystemConfigValue.EnableDualPrice":
                            _EnableDualPrice = Utility.GetStringFromObject(entity.ConfigurationValue);
                            break;
                        case "CreditCardConfigValue.DualPricePercent":
                            _DualPricePercent = Utility.GetDecimalFromObject(entity.ConfigurationValue);
                            break;
                    }
                }

                //Issue House Account
                bool bIssueHouseAccount = false;
                DateTime? vLastTransDate = null;
                decimal dTotalBaland = 0;
                string sIssueTenderType = "";
                Guid vID = Guid.NewGuid();

                if (!string.IsNullOrEmpty(oReceipt.OpenTabCardNumber) && oReceipt.SaleTypeID == Utility.HouseAccountSaleType)
                    bIssueHouseAccount = true;

                foreach (DataRow rPaymentRow in tbPaymentTable.Rows)
                {
                    sCountRows++;
                    isPreAuth = false;
                    //Create salePaymentDetail and add to receipt
                    SaleReceiptPaymentDetailEntity oPaymentDetail = new SaleReceiptPaymentDetailEntity(); ;
                    oPaymentDetail.PaidServiceFee = 0;
                    oPaymentDetail.AreaFeeAmount = 0;
                    oPaymentDetail.PartyServiceFeeAmount = 0;
                    oPaymentDetail.ServiceFee = 0;

                    if (tbPaymentTable.Columns.Contains("CreditCardRefNo"))
                    {
                        oPaymentDetail.CreditCardRefNo = rPaymentRow["CreditCardRefNo"]?.ToString();
                    }
                    tempPaidAmount = dTotalAmountTender;
                    dTotalAmountTender += oPaymentDetail.AmountTendered - oPaymentDetail.AmountReturn;

                    //add by tuanph.11.18.2019
                    if (oPaymentDetail.CreditCardTransactionType == "PreAuth")
                    {
                        dOpenTabAmount = oPaymentDetail.AmountTendered - oPaymentDetail.AmountReturn;
                        isPreAuth = true;
                    }

                    decimal dTempAmountTotal = oReceipt.TotalAmount;
                    if (IsPayBySplitEvenly && !IsFinishSale(oReceipt)) // Pay by split evenly
                    {
                        dTempAmountTotal = dBaseAmount + (decimal)oReceipt.SalesOrderFee + oReceipt.ServiceChargeTaxAmount;
                    }

                    if (dTempAmountTotal > dTotalAmountTender)
                        dTempAmountTotal = dTotalAmountTender;

                    if (dTotalAmountExcludeServiceFee <= dTotalAmountTender && !isPreAuth)
                    {
                        decimal dCurrentServiceFee = 0;

                        oPaymentDetail.PaidServiceFee = dTempAmountTotal - dTotalAmountExcludeServiceFee - dTotalPaidServiceFee;// + oReceipt.ServiceChargeTaxAmount;
                        //if (IsFinishSale(oReceipt) && sCountRows == tbPaymentTable.Rows.Count)
                        //    oPaymentDetail.PaidServiceFee = dTempAmountTotal - dTotalAmountExcludeServiceFee - dTotalPaidServiceFee - taxitem;
                        //else
                        //{
                        //    oPaymentDetail.PaidServiceFee = dTempAmountTotal - dTotalAmountExcludeServiceFee - dTotalPaidServiceFee;
                        //    if (oPaymentDetail.PaidServiceFee > oReceipt.SalesOrderFee + oReceipt.ServiceChargeTaxAmount)
                        //        oPaymentDetail.PaidServiceFee = oReceipt.SalesOrderFee + oReceipt.ServiceChargeTaxAmount;
                        //}

                        dTotalPaidServiceFee += oPaymentDetail.PaidServiceFee;

                        //add by tuanph.09.23.2019
                        dCurrentServiceFee = oPaymentDetail.PaidServiceFee;

                        if (oReceipt.PartyServiceFeeAmount > 0 && oReceipt.PartyServiceFeeAmount + oReceipt.PartyServiceFeeTaxAmount > dPartyServiceFeeAmount && dCurrentServiceFee > 0)
                        {
                            decimal tempPartyFeeAmountNeeded = RoundingUtility.Rounding.RoundUp(oReceipt.PartyServiceFeeAmount - dPartyServiceFeeAmount);
                            decimal tempPartyFeeAmount = dCurrentServiceFee > tempPartyFeeAmountNeeded ? tempPartyFeeAmountNeeded : dCurrentServiceFee;

                            oPaymentDetail.PartyServiceFeeAmount = tempPartyFeeAmount;
                            dPartyServiceFeeAmount += tempPartyFeeAmount;
                            dCurrentServiceFee -= tempPartyFeeAmount;

                            if (!IsPartyServiceFeeAmount && dCurrentServiceFee > 0)
                            {
                                tempTaxServiceCharge = dCurrentServiceFee > oReceipt.PartyServiceFeeTaxAmount ? oReceipt.PartyServiceFeeTaxAmount : dCurrentServiceFee;
                                oPaymentDetail.PartyServiceFeeAmount += tempTaxServiceCharge;// oReceipt.PartyServiceFeeTaxAmount;
                                dPartyServiceFeeAmount += tempTaxServiceCharge;
                                dCurrentServiceFee -= tempTaxServiceCharge;

                                if (oPaymentDetail.PartyServiceFeeAmount >= oReceipt.PartyServiceFeeAmount + oReceipt.PartyServiceFeeTaxAmount)
                                    IsPartyServiceFeeAmount = true;
                            }

                            //oPaymentDetail.PartyServiceFeeTaxAmount = CalculateTaxServiceCharge(oPaymentDetail.PartyServiceFeeAmount, ratioSC, oReceipt.PartyServiceFeeTaxAmount);
                            oPaymentDetail.PartyServiceFeeTaxAmount = CalculateTaxServiceCharge(oPaymentDetail.PartyServiceFeeAmount, sServiceChargeTaxRate, oReceipt.PartyServiceFeeTaxAmount, dsSaleReceipt);
                            dPartyServiceFeeTaxAmount += oPaymentDetail.PartyServiceFeeTaxAmount;
                        }

                        if (oReceipt.AreaFeeAmount > 0 && oReceipt.AreaFeeAmount + oReceipt.AreaFeeTaxAmount > dAreaFeeAmount && dCurrentServiceFee > 0)
                        {
                            decimal tempAreaFeeAmountNeeded = RoundingUtility.Rounding.RoundUp(oReceipt.AreaFeeAmount - dAreaFeeAmount);
                            decimal tempAreaFeeAmount = dCurrentServiceFee > tempAreaFeeAmountNeeded ? tempAreaFeeAmountNeeded : dCurrentServiceFee;

                            oPaymentDetail.AreaFeeAmount = tempAreaFeeAmount;
                            dAreaFeeAmount += tempAreaFeeAmount;
                            dCurrentServiceFee -= tempAreaFeeAmount;

                            if (!IsAreaFeeAmount && dCurrentServiceFee > 0)
                            {
                                tempTaxServiceCharge = dCurrentServiceFee > oReceipt.AreaFeeTaxAmount ? oReceipt.AreaFeeTaxAmount : dCurrentServiceFee;
                                oPaymentDetail.AreaFeeAmount += tempTaxServiceCharge;// oReceipt.AreaFeeTaxAmount;
                                dAreaFeeAmount += tempTaxServiceCharge;
                                dCurrentServiceFee -= tempTaxServiceCharge;

                                if (oPaymentDetail.AreaFeeAmount >= oReceipt.AreaFeeAmount + oReceipt.AreaFeeTaxAmount)
                                    IsAreaFeeAmount = true;
                            }

                            //oPaymentDetail.AreaFeeTaxAmount = CalculateTaxServiceCharge(oPaymentDetail.AreaFeeAmount, ratioSC, oReceipt.AreaFeeTaxAmount);
                            oPaymentDetail.AreaFeeTaxAmount = CalculateTaxServiceCharge(oPaymentDetail.AreaFeeAmount, sServiceChargeTaxRate, oReceipt.AreaFeeTaxAmount, dsSaleReceipt);
                            dAreaFeeTaxAmount += oPaymentDetail.AreaFeeTaxAmount;
                        }

                        if (dServiceFeeNew > 0 && dServiceFeeNew + oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount > dServiceFee && dCurrentServiceFee > 0)
                        {
                            decimal tempServiceFeeAmountNeeded = RoundingUtility.Rounding.RoundUp((decimal)dServiceFeeNew - dServiceFee);
                            decimal tempServiceFeeAmount = dCurrentServiceFee > tempServiceFeeAmountNeeded ? tempServiceFeeAmountNeeded : dCurrentServiceFee;

                            oPaymentDetail.ServiceFee = tempServiceFeeAmount;
                            dServiceFee += tempServiceFeeAmount;
                            dCurrentServiceFee -= tempServiceFeeAmount;

                            if (!IsServiceFee && dCurrentServiceFee > 0)
                            {
                                tempTaxServiceCharge = dCurrentServiceFee > oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount ? oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount : dCurrentServiceFee;
                                oPaymentDetail.ServiceFee += tempTaxServiceCharge; // oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount;
                                dServiceFee += tempTaxServiceCharge;
                                dCurrentServiceFee -= tempTaxServiceCharge;

                                if (oPaymentDetail.ServiceFee >= dServiceFeeNew + oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount)
                                    IsServiceFee = true;
                            }

                            //oPaymentDetail.ServiceFeeTaxAmount = CalculateTaxServiceCharge(oPaymentDetail.ServiceFee, ratioSC, oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount);
                            oPaymentDetail.ServiceFeeTaxAmount = CalculateTaxServiceCharge(oPaymentDetail.ServiceFee, sServiceChargeTaxRate, oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount, dsSaleReceipt);
                            dServiceFeeTaxAmount += oPaymentDetail.ServiceFeeTaxAmount;
                        }

                        if (oReceipt.AutoGratuityAmount > 0 && oReceipt.AutoGratuityAmount + oReceipt.AutoGratuityTaxAmount > dAutoGratuityAmount && dCurrentServiceFee > 0)
                        {
                            decimal tempAutoGratuityNeeded = RoundingUtility.Rounding.RoundUp(oReceipt.AutoGratuityAmount - dAutoGratuityAmount);
                            decimal tempAutoGratuityAmount = dCurrentServiceFee > tempAutoGratuityNeeded ? tempAutoGratuityNeeded : dCurrentServiceFee;

                            oPaymentDetail.AutoGratuityAmount = tempAutoGratuityAmount;

                            dAutoGratuityAmount += tempAutoGratuityAmount;
                            dCurrentServiceFee -= tempAutoGratuityAmount;

                            if (!IsAutoGratuityAmount && dCurrentServiceFee > 0)
                            {
                                tempTaxServiceCharge = dCurrentServiceFee > oReceipt.AutoGratuityTaxAmount ? oReceipt.AutoGratuityTaxAmount : dCurrentServiceFee;
                                oPaymentDetail.AutoGratuityAmount += tempTaxServiceCharge;// oReceipt.AutoGratuityTaxAmount;
                                dAutoGratuityAmount += tempTaxServiceCharge;
                                dCurrentServiceFee -= tempTaxServiceCharge;

                                if (oPaymentDetail.AutoGratuityAmount >= oReceipt.AutoGratuityAmount + oReceipt.AutoGratuityTaxAmount)
                                    IsAutoGratuityAmount = true;
                            }

                            //oPaymentDetail.AutoGratuityTaxAmount = CalculateTaxServiceCharge(oPaymentDetail.AutoGratuityAmount, ratioSC, oReceipt.AutoGratuityTaxAmount);
                            oPaymentDetail.AutoGratuityTaxAmount = CalculateTaxServiceCharge(oPaymentDetail.AutoGratuityAmount, sServiceChargeTaxRate, oReceipt.AutoGratuityTaxAmount, dsSaleReceipt);
                            dAutoGratuityTaxAmount += oPaymentDetail.AutoGratuityTaxAmount;
                        }

                        #region
                        //if (oPaymentDetail.PaidServiceFee == oPaymentDetail.AmountTendered - oPaymentDetail.AmountReturn) // Compare
                        //{
                        //    decimal tempVal = oPaymentDetail.TaxAmountByPaymentModeTaxCustomFee - (oPaymentDetail.AutoGratuityTaxAmount + oPaymentDetail.AreaFeeTaxAmount + oPaymentDetail.PartyServiceFeeTaxAmount + oPaymentDetail.ServiceFeeTaxAmount);
                        //    if (tempVal != 0)
                        //    {
                        //        if (oPaymentDetail.ServiceFeeTaxAmount != 0 && tempVal != 0)
                        //        {
                        //            oPaymentDetail.ServiceFeeTaxAmount += tempVal;
                        //            tempVal = 0;
                        //        }
                        //        if (oPaymentDetail.PartyServiceFeeTaxAmount != 0 && tempVal != 0)
                        //        {
                        //            oPaymentDetail.PartyServiceFeeTaxAmount += tempVal;
                        //            tempVal = 0;
                        //        }
                        //        if (oPaymentDetail.AreaFeeTaxAmount != 0 && tempVal != 0)
                        //        {
                        //            oPaymentDetail.AreaFeeTaxAmount += tempVal;
                        //            tempVal = 0;
                        //        }
                        //        if (oPaymentDetail.AutoGratuityTaxAmount != 0 && tempVal != 0)
                        //        {
                        //            oPaymentDetail.ServiceFeeTaxAmount += tempVal;
                        //            tempVal = 0;
                        //        }
                        //    }
                        //}

                        //==========================================================================

                        #region Tax Service Charge

                        //if (oReceipt.AutoGratuityAmount > 0 && oReceipt.AutoGratuityAmount + oReceipt.AutoGratuityTaxAmount > dAutoGratuityAmount && dCurrentServiceFee > 0)
                        //{
                        //    if (!IsAutoGratuityAmount && dCurrentServiceFee > 0)
                        //    {
                        //        tempTaxServiceCharge = dCurrentServiceFee > oReceipt.AutoGratuityTaxAmount ? oReceipt.AutoGratuityTaxAmount : dCurrentServiceFee;
                        //        oPaymentDetail.AutoGratuityAmount += tempTaxServiceCharge;
                        //        dAutoGratuityAmount += tempTaxServiceCharge;
                        //        dCurrentServiceFee -= tempTaxServiceCharge;

                        //        if (oPaymentDetail.AutoGratuityAmount >= oReceipt.AutoGratuityAmount + oReceipt.AutoGratuityTaxAmount)
                        //            IsAutoGratuityAmount = true;

                        //        oPaymentDetail.AutoGratuityTaxAmount = tempTaxServiceCharge;
                        //        dAutoGratuityTaxAmount += oPaymentDetail.AutoGratuityTaxAmount;
                        //    }
                        //}

                        //if (oReceipt.AreaFeeAmount > 0 && oReceipt.AreaFeeAmount + oReceipt.AreaFeeTaxAmount > dAreaFeeAmount && dCurrentServiceFee > 0)
                        //{
                        //    if (!IsAreaFeeAmount && dCurrentServiceFee > 0)
                        //    {
                        //        tempTaxServiceCharge = dCurrentServiceFee > oReceipt.AreaFeeTaxAmount ? oReceipt.AreaFeeTaxAmount : dCurrentServiceFee;
                        //        oPaymentDetail.AreaFeeAmount += tempTaxServiceCharge;
                        //        dAreaFeeAmount += tempTaxServiceCharge;
                        //        dCurrentServiceFee -= tempTaxServiceCharge;

                        //        if (oPaymentDetail.AreaFeeAmount >= oReceipt.AreaFeeAmount + oReceipt.AreaFeeTaxAmount)
                        //            IsAreaFeeAmount = true;

                        //        oPaymentDetail.AreaFeeTaxAmount = tempTaxServiceCharge;
                        //        dAreaFeeTaxAmount += oPaymentDetail.AreaFeeTaxAmount;
                        //    }
                        //}

                        //if (oReceipt.PartyServiceFeeAmount > 0 && oReceipt.PartyServiceFeeAmount + oReceipt.PartyServiceFeeTaxAmount > dPartyServiceFeeAmount && dCurrentServiceFee > 0)
                        //{
                        //    if (!IsPartyServiceFeeAmount && dCurrentServiceFee > 0)
                        //    {
                        //        tempTaxServiceCharge = dCurrentServiceFee > oReceipt.PartyServiceFeeTaxAmount ? oReceipt.PartyServiceFeeTaxAmount : dCurrentServiceFee;
                        //        oPaymentDetail.PartyServiceFeeAmount += tempTaxServiceCharge;
                        //        dPartyServiceFeeAmount += tempTaxServiceCharge;
                        //        dCurrentServiceFee -= tempTaxServiceCharge;

                        //        if (oPaymentDetail.PartyServiceFeeAmount >= oReceipt.PartyServiceFeeAmount + oReceipt.PartyServiceFeeTaxAmount)
                        //            IsPartyServiceFeeAmount = true;

                        //        oPaymentDetail.PartyServiceFeeTaxAmount = tempTaxServiceCharge;
                        //        dPartyServiceFeeTaxAmount += oPaymentDetail.PartyServiceFeeTaxAmount;
                        //    }
                        //}

                        //if (dServiceFeeNew > 0 && dServiceFeeNew + oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount > dServiceFee && dCurrentServiceFee > 0)
                        //{
                        //    if (!IsServiceFee && dCurrentServiceFee > 0)
                        //    {
                        //        tempTaxServiceCharge = dCurrentServiceFee > oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount ? oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount : dCurrentServiceFee;
                        //        oPaymentDetail.ServiceFee += tempTaxServiceCharge;
                        //        dServiceFee += tempTaxServiceCharge;
                        //        dCurrentServiceFee -= tempTaxServiceCharge;

                        //        if (oPaymentDetail.ServiceFee >= dServiceFeeNew + oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount)
                        //            IsServiceFee = true;

                        //        oPaymentDetail.ServiceFeeTaxAmount = tempTaxServiceCharge;
                        //        dServiceFeeTaxAmount += oPaymentDetail.ServiceFeeTaxAmount;
                        //    }
                        //}

                        #endregion

                        #endregion
                    }

                    if (oPaymentDetail.CreatedDate == null || oPaymentDetail.CreatedDate == DateTime.MinValue)
                        oPaymentDetail.CreatedDate = DateTime.Now;

                    //Trung Add
                    vLastTransDate = oPaymentDetail.CreatedDate;

                    oReceipt.SaleReceiptPaymentList.Add(oPaymentDetail);

                    if (IsFinishSale(oReceipt) && sCountRows == tbPaymentTable.Rows.Count) // Finish sale
                    {
                        UpdateTaxServiceChargeinPayment(dAutoGratuityTaxAmount, dAreaFeeTaxAmount, dPartyServiceFeeTaxAmount, dServiceFeeTaxAmount, oReceipt);
                    }

                    //get giftCardPayment 
                    //if (oPaymentDetail.PaymentMethod.PaymentMethodid == (int)PaymentTypes.GIFTCARD
                    //    && rPaymentRow["GiftCardCode"] != null && rPaymentRow["GiftCardCode"].ToString() != "")
                    if (oPaymentDetail.PaymentMethodID == (int)PaymentTypes.GIFTCARD)
                    {
                        oPaymentDetail.GiftCardCode = Utility.GetStringFromRow("GiftCardCode", rPaymentRow);
                        srpdeGiftCardPayment = oPaymentDetail;
                    }
                    if (oReceipt.TransactionStatusID == TransactionStatus.RETURN)
                        UpdateValuePaymentDetailsForRETURNSaleReceipt(oPaymentDetail);
                    //dTotalAmountTender += oPaymentDetail.AmountTendered;

                    if (dTotalAmountTender >= oReceipt.TotalAmount)
                        oPaymentDetail.PaidPayout = GetPaidPayout(dsSaleReceipt);

                    int cashAdjust = 1;
                    if (_EnableDualPrice == "1" && _DualPricePercent > 0)
                    {
                        sql = $"select IsDualPrice from PaymentMethods where PaymentMethodID = '{oPaymentDetail.PaymentMethodID}'";
                        var tempResult = Helper.CreateQuerySelectUnique(true, sql);
                        cashAdjust = Utility.GetBoolFromObject(tempResult) ? 2 : 1;
                    }
                    else
                    {
                        sql = $"select CashAdjust from PaymentMethods where PaymentMethodID = '{oPaymentDetail.PaymentMethodID}'";
                        var tempResult = Helper.CreateQuerySelectUnique(true, sql);
                        cashAdjust = Utility.GetIntFromObject(tempResult);
                    }

                    #region Commnet

                    //if (oPaymentDetail.PaymentMethod.PaymentMethodid == 2 || cashAdjust == 2 || (_svcFee > 0 && _cashDiscount == 0 && oPaymentDetail.PaymentMethod.PaymentMethodid != -1 && oPaymentDetail.PaymentMethod.PaymentMethodid != -2 && oPaymentDetail.PaymentMethod.PaymentMethodid != -3))
                    //{
                    //    if (oPaymentDetail.PaidServiceFee == 0 || oPaymentDetail.SVCFeeAmount == 0 || (oPaymentDetail.PaymentMethod.PaymentMethodid == 3 && _ApplyCustomFeeWhenPurchaseGiftCard != "1"))
                    //    {
                    //        oPaymentDetail.SVCFeeForServiceCharge = oPaymentDetail.SVCFeeForServiceFee = oPaymentDetail.SVCFeeForPartyServiceFeeAmount = oPaymentDetail.SVCFeeForAreaFeeAmount = oPaymentDetail.SVCFeeForAutoGratuityAmount = 0;
                    //    }
                    //    else if (isApplyTaxCustomFee) // Apply tax custom fee
                    //    {
                    //        decimal taxsc = oPaymentDetail.AutoGratuityTaxAmount + oPaymentDetail.AreaFeeTaxAmount + oPaymentDetail.PartyServiceFeeTaxAmount + oPaymentDetail.ServiceFeeTaxAmount;
                    //        oPaymentDetail.SVCFeeForAutoGratuityAmount = CalculateSVCFee(oPaymentDetail.AutoGratuityAmount - oPaymentDetail.AutoGratuityTaxAmount, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee, isApplyTaxCustomFee, oReceipt.SVCFeeTaxRate, oPaymentDetail.SVCFeeTaxAmount);
                    //        oPaymentDetail.SVCFeeForAreaFeeAmount = CalculateSVCFee(oPaymentDetail.AreaFeeAmount - oPaymentDetail.AreaFeeTaxAmount, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee, isApplyTaxCustomFee, oReceipt.SVCFeeTaxRate, oPaymentDetail.SVCFeeTaxAmount);
                    //        oPaymentDetail.SVCFeeForPartyServiceFeeAmount = CalculateSVCFee(oPaymentDetail.PartyServiceFeeAmount - oPaymentDetail.PartyServiceFeeTaxAmount, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee, isApplyTaxCustomFee, oReceipt.SVCFeeTaxRate, oPaymentDetail.SVCFeeTaxAmount);
                    //        oPaymentDetail.SVCFeeForServiceFee = CalculateSVCFee(oPaymentDetail.ServiceFee - oPaymentDetail.ServiceFeeTaxAmount, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee, isApplyTaxCustomFee, oReceipt.SVCFeeTaxRate, oPaymentDetail.SVCFeeTaxAmount);
                    //        oPaymentDetail.SVCFeeForServiceCharge = CalculateSVCFee(oPaymentDetail.PaidServiceFee - taxsc, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee, isApplyTaxCustomFee, oReceipt.SVCFeeTaxRate, oPaymentDetail.SVCFeeTaxAmount);
                    //    }
                    //    else
                    //    {
                    //        oPaymentDetail.SVCFeeForServiceCharge = CalculateSVCFee(oPaymentDetail.PaidServiceFee, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee);
                    //        oPaymentDetail.SVCFeeForServiceFee = CalculateSVCFee(oPaymentDetail.ServiceFee, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee);
                    //        oPaymentDetail.SVCFeeForPartyServiceFeeAmount = CalculateSVCFee(oPaymentDetail.PartyServiceFeeAmount, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee);
                    //        oPaymentDetail.SVCFeeForAreaFeeAmount = CalculateSVCFee(oPaymentDetail.AreaFeeAmount, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee);
                    //        oPaymentDetail.SVCFeeForAutoGratuityAmount = CalculateSVCFee(oPaymentDetail.AutoGratuityAmount, _svcFee, _svcFeeType, _dTaxIncludeInSVCFee);
                    //    }

                    //    #region Compare Custom Fee For Service Charge
                    //    decimal tempTotalSVCFee = oPaymentDetail.SVCFeeForServiceFee + oPaymentDetail.SVCFeeForPartyServiceFeeAmount +
                    //        oPaymentDetail.SVCFeeForAreaFeeAmount + oPaymentDetail.SVCFeeForAutoGratuityAmount;

                    //    if (oPaymentDetail.SVCFeeForServiceCharge != tempTotalSVCFee)
                    //    {
                    //        decimal tempVal = tempTotalSVCFee - oPaymentDetail.SVCFeeForServiceCharge;

                    //        if (oPaymentDetail.SVCFeeForPartyServiceFeeAmount > 0 && tempVal != 0)
                    //        {
                    //            oPaymentDetail.SVCFeeForPartyServiceFeeAmount -= tempVal;
                    //            tempVal = 0;
                    //        }
                    //        else if (oPaymentDetail.SVCFeeForAreaFeeAmount > 0 && tempVal != 0)
                    //        {
                    //            oPaymentDetail.SVCFeeForAreaFeeAmount -= tempVal;
                    //            tempVal = 0;
                    //        }
                    //        else if (oPaymentDetail.SVCFeeForServiceFee > 0 && tempVal != 0)
                    //        {
                    //            oPaymentDetail.SVCFeeForServiceFee -= tempVal;
                    //            tempVal = 0;
                    //        }
                    //        else if (oPaymentDetail.SVCFeeForAutoGratuityAmount > 0 && tempVal != 0)
                    //        {
                    //            oPaymentDetail.SVCFeeForAutoGratuityAmount -= tempVal;
                    //            tempVal = 0;
                    //        }
                    //    }

                    //    #endregion

                    //    if (oPaymentDetail.PaymentMethod.PaymentMethodid == 1 || (cashAdjust != 2 && _svcFee > 0 && _cashDiscount == 0)) // Cash
                    //    {
                    //        oPaymentDetail.MerchantFeeForServiceFee = oPaymentDetail.MerchantFeeForAreaFeeAmount = oPaymentDetail.MerchantFeeForPartyServiceFeeAmount = oPaymentDetail.MerchantFeeForAutoGratuityAmount = 0;
                    //    }
                    //    else
                    //    {
                    //        decimal tempMerchantFeeForServiceCharge = 0;
                    //        if (isApplyTaxCustomFee) // Apply tax custom fee
                    //        {
                    //            decimal taxsc = oPaymentDetail.AutoGratuityTaxAmount + oPaymentDetail.AreaFeeTaxAmount + oPaymentDetail.PartyServiceFeeTaxAmount + oPaymentDetail.ServiceFeeTaxAmount;
                    //            tempMerchantFeeForServiceCharge = CalculateMerchantFee(oPaymentDetail.PaidServiceFee - taxsc, _merchantFee);

                    //            oPaymentDetail.MerchantFeeForServiceFee = CalculateMerchantFee((oPaymentDetail.ServiceFee - oPaymentDetail.ServiceFeeTaxAmount) + oPaymentDetail.SVCFeeForServiceFee, _merchantFee);
                    //            oPaymentDetail.MerchantFeeForAreaFeeAmount = CalculateMerchantFee((oPaymentDetail.AreaFeeAmount - oPaymentDetail.AreaFeeTaxAmount) + oPaymentDetail.SVCFeeForAreaFeeAmount, _merchantFee);
                    //            oPaymentDetail.MerchantFeeForPartyServiceFeeAmount = CalculateMerchantFee((oPaymentDetail.PartyServiceFeeAmount - oPaymentDetail.PartyServiceFeeTaxAmount) + oPaymentDetail.SVCFeeForPartyServiceFeeAmount, _merchantFee);
                    //            oPaymentDetail.MerchantFeeForAutoGratuityAmount = CalculateMerchantFee((oPaymentDetail.AutoGratuityAmount - oPaymentDetail.AutoGratuityTaxAmount) + oPaymentDetail.SVCFeeForAutoGratuityAmount, _merchantFee);
                    //        }
                    //        else
                    //        {
                    //            tempMerchantFeeForServiceCharge = CalculateMerchantFee(oPaymentDetail.PaidServiceFee, _merchantFee);

                    //            oPaymentDetail.MerchantFeeForServiceFee = CalculateMerchantFee(oPaymentDetail.ServiceFee + oPaymentDetail.SVCFeeForServiceFee, _merchantFee);
                    //            oPaymentDetail.MerchantFeeForAreaFeeAmount = CalculateMerchantFee(oPaymentDetail.AreaFeeAmount + oPaymentDetail.SVCFeeForAreaFeeAmount, _merchantFee);
                    //            oPaymentDetail.MerchantFeeForPartyServiceFeeAmount = CalculateMerchantFee(oPaymentDetail.PartyServiceFeeAmount + oPaymentDetail.SVCFeeForPartyServiceFeeAmount, _merchantFee);
                    //            oPaymentDetail.MerchantFeeForAutoGratuityAmount = CalculateMerchantFee(oPaymentDetail.AutoGratuityAmount + oPaymentDetail.SVCFeeForAutoGratuityAmount, _merchantFee);
                    //        }

                    //        #region Compare Merchant Fee For Service Charge

                    //        decimal tempTotalMerchantFee = oPaymentDetail.MerchantFeeForServiceFee + oPaymentDetail.MerchantFeeForAreaFeeAmount +
                    //        oPaymentDetail.MerchantFeeForPartyServiceFeeAmount + oPaymentDetail.MerchantFeeForAutoGratuityAmount;

                    //        if (tempMerchantFeeForServiceCharge != tempTotalMerchantFee)
                    //        {
                    //            decimal tempVal = tempTotalMerchantFee - tempMerchantFeeForServiceCharge;

                    //            if (oPaymentDetail.MerchantFeeForPartyServiceFeeAmount > 0 && tempVal != 0)
                    //            {
                    //                oPaymentDetail.MerchantFeeForPartyServiceFeeAmount -= tempVal;
                    //                tempVal = 0;
                    //            }
                    //            else if (oPaymentDetail.MerchantFeeForAreaFeeAmount > 0 && tempVal != 0)
                    //            {
                    //                oPaymentDetail.MerchantFeeForAreaFeeAmount -= tempVal;
                    //                tempVal = 0;
                    //            }
                    //            else if (oPaymentDetail.MerchantFeeForServiceFee > 0 && tempVal != 0)
                    //            {
                    //                oPaymentDetail.MerchantFeeForServiceFee -= tempVal;
                    //                tempVal = 0;
                    //            }
                    //            else if (oPaymentDetail.MerchantFeeForAutoGratuityAmount > 0 && tempVal != 0)
                    //            {
                    //                oPaymentDetail.MerchantFeeForAutoGratuityAmount -= tempVal;
                    //                tempVal = 0;
                    //            }
                    //        }

                    //        #endregion
                    //    }

                    //    if (!string.IsNullOrWhiteSpace(oReceipt.ReceiptInfo))
                    //    {
                    //        var tempModel = Utility.ParseJsonToReceiptInfo(oReceipt.ReceiptInfo);
                    //        if (tempModel.RemoveSVCFeeAndCashDiscount)
                    //        {
                    //            oPaymentDetail.SVCFeeForServiceCharge = 0;
                    //            oPaymentDetail.SVCFeeForServiceFee = 0;
                    //            oPaymentDetail.SVCFeeForPartyServiceFeeAmount = 0;
                    //            oPaymentDetail.SVCFeeForAreaFeeAmount = 0;
                    //            oPaymentDetail.SVCFeeForAutoGratuityAmount = 0;
                    //        }
                    //    }
                    //}
                    //else
                    //{
                    //    if (oPaymentDetail.PaymentMethod.PaymentMethodid == -2 || oPaymentDetail.PaymentMethod.PaymentMethodid == -3)
                    //    {
                    //        decimal tempMerchantFeeForServiceCharge = 0;
                    //        if (isApplyTaxCustomFee)
                    //        {
                    //            decimal taxsc = oPaymentDetail.AutoGratuityTaxAmount + oPaymentDetail.AreaFeeTaxAmount + oPaymentDetail.PartyServiceFeeTaxAmount + oPaymentDetail.ServiceFeeTaxAmount;
                    //            tempMerchantFeeForServiceCharge = CalculateMerchantFee(oPaymentDetail.PaidServiceFee - taxsc, _merchantFee);
                    //            oPaymentDetail.MerchantFeeForServiceFee = CalculateMerchantFee(oPaymentDetail.ServiceFee - oPaymentDetail.ServiceFeeTaxAmount, _merchantFee);
                    //            oPaymentDetail.MerchantFeeForAreaFeeAmount = CalculateMerchantFee(oPaymentDetail.AreaFeeAmount - oPaymentDetail.AreaFeeTaxAmount, _merchantFee);
                    //            oPaymentDetail.MerchantFeeForPartyServiceFeeAmount = CalculateMerchantFee(oPaymentDetail.PartyServiceFeeAmount - oPaymentDetail.PartyServiceFeeTaxAmount, _merchantFee);
                    //            oPaymentDetail.MerchantFeeForAutoGratuityAmount = CalculateMerchantFee(oPaymentDetail.AutoGratuityAmount - oPaymentDetail.AutoGratuityTaxAmount, _merchantFee);
                    //        }
                    //        else
                    //        {
                    //            tempMerchantFeeForServiceCharge = CalculateMerchantFee(oPaymentDetail.PaidServiceFee, _merchantFee);
                    //            oPaymentDetail.MerchantFeeForServiceFee = CalculateMerchantFee(oPaymentDetail.ServiceFee, _merchantFee);
                    //            oPaymentDetail.MerchantFeeForAreaFeeAmount = CalculateMerchantFee(oPaymentDetail.AreaFeeAmount, _merchantFee);
                    //            oPaymentDetail.MerchantFeeForPartyServiceFeeAmount = CalculateMerchantFee(oPaymentDetail.PartyServiceFeeAmount, _merchantFee);
                    //            oPaymentDetail.MerchantFeeForAutoGratuityAmount = CalculateMerchantFee(oPaymentDetail.AutoGratuityAmount, _merchantFee);
                    //        }

                    //        #region Compare Merchant Fee For Service Charge

                    //        decimal tempTotalMerchantFee = oPaymentDetail.MerchantFeeForServiceFee + oPaymentDetail.MerchantFeeForAreaFeeAmount +
                    //        oPaymentDetail.MerchantFeeForPartyServiceFeeAmount + oPaymentDetail.MerchantFeeForAutoGratuityAmount;

                    //        if (tempMerchantFeeForServiceCharge != tempTotalMerchantFee)
                    //        {
                    //            decimal tempVal = tempTotalMerchantFee - tempMerchantFeeForServiceCharge;
                    //            if (oPaymentDetail.MerchantFeeForPartyServiceFeeAmount > 0 && tempVal != 0)
                    //            {
                    //                oPaymentDetail.MerchantFeeForPartyServiceFeeAmount -= tempVal;
                    //                tempVal = 0;
                    //            }
                    //            else if (oPaymentDetail.MerchantFeeForAreaFeeAmount > 0 && tempVal != 0)
                    //            {
                    //                oPaymentDetail.MerchantFeeForAreaFeeAmount -= tempVal;
                    //                tempVal = 0;
                    //            }
                    //            else if (oPaymentDetail.MerchantFeeForServiceFee > 0 && tempVal != 0)
                    //            {
                    //                oPaymentDetail.MerchantFeeForServiceFee -= tempVal;
                    //                tempVal = 0;
                    //            }
                    //            else if (oPaymentDetail.MerchantFeeForAutoGratuityAmount > 0 && tempVal != 0)
                    //            {
                    //                oPaymentDetail.MerchantFeeForAutoGratuityAmount -= tempVal;
                    //                tempVal = 0;
                    //            }
                    //        }

                    //        #endregion
                    //    }
                    //    else
                    //    {
                    //        oPaymentDetail.MerchantFeeForServiceFee = 0;
                    //        oPaymentDetail.MerchantFeeForAreaFeeAmount = 0;
                    //        oPaymentDetail.MerchantFeeForPartyServiceFeeAmount = 0;
                    //        oPaymentDetail.MerchantFeeForAutoGratuityAmount = 0;
                    //    }
                    //}

                    #endregion

                    //Calculate SVC Fee for Gratuity, Service Charge
                    CalculateCustomFeeForServiceCharge(oPaymentDetail, oReceipt, isApplyTaxCustomFee, cashAdjust, _svcFee, _cashDiscount, _merchantFee, _svcFeeType, _ApplyCustomFeeWhenPurchaseGiftCard, _dTaxIncludeInSVCFee);

                    // tuanph.11.18.2019 delete PreAuth when captured
                    if (oPaymentDetail.CreditCardTransactionType == "PreAuthCaptured")
                    {
                        //RemoveCreditCardSaleReceiptPaymentDetails(session, oPaymentDetail.CreditCardAuthCode);
                        oPaymentDetail.CreatedDate = DateTime.Now;
                        BLogicServerLogger.Error($"# ProccessPayment => SavePaymentDetail => DeletePreAuthTransaction");
                    }
                    BLogicServerLogger.Error($"# ProccessPayment => SavePaymentDetail => session.Save(oPaymentDetail)");
                    //Trung Add 2024.06.03 Update Balance (House Account)

                }

            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("", ex, new List<object>() { SaleReceiptID });
            }
        }

        private bool IsFinishSale(SaleReceiptEntity sre)
        {
            if (sre == null)
                return false;
            if (sre.TransactionStatusID == null)
                return false;
            if (sre.TransactionStatusID == TransactionStatus.FINISHED)
                return true;

            return false;
        }

        public decimal CalculateTaxServiceCharge(decimal sAmount, decimal sPercent, decimal sTotalTaxByServiceCharge, DataSet dsSaleReceipt)
        {
            decimal stax = 0;
            try
            {
                DataTable dtSaleReceiptServiceChargeTaxDetails = null;
                if (dsSaleReceipt.Tables.Contains("SaleReceiptServiceChargeTaxDetails"))
                    dtSaleReceiptServiceChargeTaxDetails = dsSaleReceipt.Tables["SaleReceiptServiceChargeTaxDetails"];

                decimal temp = 0;
                if (dtSaleReceiptServiceChargeTaxDetails == null || dtSaleReceiptServiceChargeTaxDetails.Rows.Count == 0)
                {
                    if (sAmount == 0 || sTotalTaxByServiceCharge == 0 || sPercent == 0)
                        return 0;
                    temp = (sAmount / (1 + sPercent / 100));
                    stax = Utility.RoundUp(temp * sPercent / 100);
                    return stax;
                }
                else
                {
                    foreach (DataRow dataRow in dtSaleReceiptServiceChargeTaxDetails.Rows)
                    {
                        decimal sPercentByServiceCharge = Utility.GetDecimalFromRow("ServiceChargeTaxRate", dataRow);
                        if (sAmount == 0 || sTotalTaxByServiceCharge == 0 || sPercentByServiceCharge == 0)
                        {
                            stax += 0;
                        }
                        else
                        {
                            temp = sAmount * sPercentByServiceCharge / 100;
                            stax += Utility.RoundUp(temp / (1 + sPercent / 100));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Error("#### CalculateTaxServiceCharge with error: ", ex.Message, ex);
            }
            return stax;
        }

        public void UpdateTaxServiceChargeinPayment(decimal dAutoGratuityTaxAmount, decimal dAreaFeeTaxAmount, decimal dPartyServiceFeeTaxAmount, decimal dServiceFeeTaxAmount,
                              SaleReceiptEntity oReceipt)
        {
            try
            {
                if (oReceipt == null)
                    return;

                if (oReceipt.SalesOrderFee == 0 || oReceipt.ServiceChargeTaxRate == 0)
                    return;
                if (oReceipt.SaleReceiptPaymentList == null)
                    return;

                decimal tempsc = 0;

                #region ServiceFee

                if (dServiceFeeTaxAmount != 0 && dServiceFeeTaxAmount != oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount)
                {
                    tempsc = oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount - dServiceFeeTaxAmount;
                    if (tempsc != 0)
                    {
                        for (int i = oReceipt.SaleReceiptPaymentList.Count - 1; i >= 0; i--)
                        {
                            SaleReceiptPaymentDetailEntity payment = oReceipt.SaleReceiptPaymentList[i] as SaleReceiptPaymentDetailEntity;
                            if (payment == null) continue;
                            if (payment.ServiceFeeTaxAmount != 0)
                            {
                                payment.ServiceFeeTaxAmount += tempsc;
                                break;
                            }
                        }
                    }
                }
                else if (dServiceFeeTaxAmount == 0 && dServiceFeeTaxAmount != oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount)
                {
                    tempsc = oReceipt.ServiceFeeTaxAmount + oReceipt.ExtraFeeTaxAmount - dServiceFeeTaxAmount;
                    if (tempsc != 0)
                    {
                        for (int i = oReceipt.SaleReceiptPaymentList.Count - 1; i >= 0; i--)
                        {
                            SaleReceiptPaymentDetailEntity payment = oReceipt.SaleReceiptPaymentList[i] as SaleReceiptPaymentDetailEntity;
                            if (payment == null) continue;
                            if (payment.ServiceFee != 0)
                            {
                                payment.ServiceFeeTaxAmount += tempsc;
                                break;
                            }
                        }
                    }
                }
                #endregion

                #region PartyServiceFee
                if (dPartyServiceFeeTaxAmount != 0 && dPartyServiceFeeTaxAmount != oReceipt.PartyServiceFeeTaxAmount)
                {
                    tempsc = oReceipt.PartyServiceFeeTaxAmount - dPartyServiceFeeTaxAmount;
                    if (tempsc != 0)
                    {
                        for (int i = oReceipt.SaleReceiptPaymentList.Count - 1; i >= 0; i--)
                        {
                            SaleReceiptPaymentDetailEntity payment = oReceipt.SaleReceiptPaymentList[i] as SaleReceiptPaymentDetailEntity;
                            if (payment == null) continue;
                            if (payment.PartyServiceFeeTaxAmount != 0)
                            {
                                payment.PartyServiceFeeTaxAmount += tempsc;
                                break;
                            }
                        }
                    }
                }
                else if (dPartyServiceFeeTaxAmount == 0 && dPartyServiceFeeTaxAmount != oReceipt.PartyServiceFeeTaxAmount)
                {
                    tempsc = oReceipt.PartyServiceFeeTaxAmount - dPartyServiceFeeTaxAmount;
                    if (tempsc != 0)
                    {
                        for (int i = oReceipt.SaleReceiptPaymentList.Count - 1; i >= 0; i--)
                        {
                            SaleReceiptPaymentDetailEntity payment = oReceipt.SaleReceiptPaymentList[i] as SaleReceiptPaymentDetailEntity;
                            if (payment == null) continue;
                            if (payment.PartyServiceFeeAmount != 0)
                            {
                                payment.PartyServiceFeeTaxAmount += tempsc;
                                break;
                            }
                        }
                    }
                }
                #endregion

                #region AreaFee
                if (dAreaFeeTaxAmount != 0 && dAreaFeeTaxAmount != oReceipt.AreaFeeTaxAmount)
                {
                    tempsc = oReceipt.AreaFeeTaxAmount - dAreaFeeTaxAmount;
                    if (tempsc != 0)
                    {
                        for (int i = oReceipt.SaleReceiptPaymentList.Count - 1; i >= 0; i--)
                        {
                            SaleReceiptPaymentDetailEntity payment = oReceipt.SaleReceiptPaymentList[i] as SaleReceiptPaymentDetailEntity;
                            if (payment == null) continue;
                            if (payment.AreaFeeTaxAmount != 0)
                            {
                                payment.AreaFeeTaxAmount += tempsc;
                                break;
                            }
                        }
                    }
                }
                else if (dAreaFeeTaxAmount == 0 && dAreaFeeTaxAmount != oReceipt.AreaFeeTaxAmount)
                {
                    tempsc = oReceipt.AreaFeeTaxAmount - dAreaFeeTaxAmount;
                    if (tempsc != 0)
                    {
                        for (int i = oReceipt.SaleReceiptPaymentList.Count - 1; i >= 0; i--)
                        {
                            SaleReceiptPaymentDetailEntity payment = oReceipt.SaleReceiptPaymentList[i] as SaleReceiptPaymentDetailEntity;
                            if (payment == null) continue;
                            if (payment.AreaFeeAmount != 0)
                            {
                                payment.AreaFeeTaxAmount += tempsc;
                                break;
                            }
                        }
                    }
                }
                #endregion

                #region AutoGratuity

                if (dAutoGratuityTaxAmount != 0 && dAutoGratuityTaxAmount != oReceipt.AutoGratuityTaxAmount)
                {
                    tempsc = oReceipt.AutoGratuityTaxAmount - dAutoGratuityTaxAmount;
                    if (tempsc != 0)
                    {
                        for (int i = oReceipt.SaleReceiptPaymentList.Count - 1; i >= 0; i--)
                        {
                            SaleReceiptPaymentDetailEntity payment = oReceipt.SaleReceiptPaymentList[i] as SaleReceiptPaymentDetailEntity;
                            if (payment == null) continue;
                            if (payment.AutoGratuityTaxAmount != 0)
                            {
                                payment.AutoGratuityTaxAmount += tempsc;
                                break;
                            }
                        }
                    }
                }
                else if (dAutoGratuityTaxAmount == 0 && dAutoGratuityTaxAmount != oReceipt.AutoGratuityTaxAmount)
                {
                    tempsc = oReceipt.AutoGratuityTaxAmount - dAutoGratuityTaxAmount;
                    if (tempsc != 0)
                    {
                        for (int i = oReceipt.SaleReceiptPaymentList.Count - 1; i >= 0; i--)
                        {
                            SaleReceiptPaymentDetailEntity payment = oReceipt.SaleReceiptPaymentList[i] as SaleReceiptPaymentDetailEntity;
                            if (payment == null) continue;
                            if (payment.AutoGratuityAmount != 0)
                            {
                                payment.AutoGratuityTaxAmount += tempsc;
                                break;
                            }
                        }
                    }
                }
                #endregion
            }
            catch (Exception ex)
            {
                BLogicLogger.Error("#### UpdateTaxServiceChargeinPayment with error: ", ex.Message, ex);
            }
        }

        protected virtual void UpdateValuePaymentDetailsForRETURNSaleReceipt(SaleReceiptPaymentDetailEntity srpde)
        {
            srpde.AmountReturn *= -1;
            srpde.AmountTendered *= -1;
        }

        private decimal GetPaidPayout(DataSet dsSaleReceipt)//SaleReceiptEntity  oReceipt)
        {
            decimal dReturn = 0;
            decimal dTemp = 0;
            string sSRDname = "SaleReceiptDetails";
            if (dsSaleReceipt == null)
                return dReturn;
            if (!dsSaleReceipt.Tables.Contains(sSRDname))
                return dReturn;

            DataTable dtDetail = dsSaleReceipt.Tables[sSRDname];
            if (dtDetail == null || dtDetail.Rows.Count == 0)
                return dReturn;

            DataTable dtItem = null;
            if (dsSaleReceipt.Tables.Contains("Items"))
                dtItem = dsSaleReceipt.Tables["Items"];

            string itemid = string.Empty;
            DataRow[] drs;
            foreach (DataRow row in dtDetail.Rows)
            {
                dTemp = Utility.GetDecimalFromRow("ExtendedPrice", row);
                bool isPaidOut = false;
                if (dTemp < 0)
                {
                    itemid = Utility.GetStringFromRow("ItemID", row);
                    if (dtItem != null && dtItem.Rows.Count > 0)
                    {
                        drs = dtItem.Select("ItemID='" + itemid + "' AND (DeptDeptID='-1' OR DeptDeptID='-3')");
                        if (drs.Length > 0)
                            isPaidOut = true;
                    }

                    if (isPaidOut)
                        dReturn += dTemp;
                }
            }

            //foreach (SaleReceiptDetailEntity srde in oReceipt.SaleReceiptDetailList )
            //{
            //    if (srde.ExtendedPrice < 0)
            //        dReturn += srde.ExtendedPrice;
            //}
            return dReturn;
        }

    }
}
