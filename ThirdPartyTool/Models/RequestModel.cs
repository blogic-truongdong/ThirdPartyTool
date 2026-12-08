using System;
using System.Collections.Generic;

namespace ThirdPartyTool.Models
{
    public class RequestModel
    {
        public string GroupID { get; set; }
        public string SaleReceiptID { get; set; }
        public string SaleReceiptPaymentDetailID { get; set; }
        public bool IsSelectedItem { get; set; }
        public decimal TaxAmount { get; set; }
        public decimal TotalAmount { get; set; }
        /// <summary>Refund items on a card: the SVC fee is not given back (only price and tax); it stays on the ticket as saved.</summary>
        public bool KeepSvcFee { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public string ShiftID { get; set; }
        public decimal OpeningAmount { get; set; }
        public decimal ClosingAmount { get; set; }
        /// <summary>Cash in / cash out entries (DropPayout) of the shift that were changed on the Edit shift screen.</summary>
        public List<CashMoveEdit> CashMoveEdits { get; set; } = new List<CashMoveEdit>();
        public RefundValues refundValues { get; set; } = new RefundValues();
        public ServiceChargeValues serviceChargesValues { get; set; } = new ServiceChargeValues();
        public List<ObjectValues> objectValues { get; set; } = new List<ObjectValues>();
        public SpecialItemValues specialItemValues { get; set; } = new SpecialItemValues();
    }

    /// <summary>
    /// One cash in / cash out entry (dbo.DropPayout) as loaded and as edited, or a new one (IsNew) to insert.
    /// Type and time of a saved entry never change: the POS
    /// reports treat the types differently, and the shift reports go by ShiftID while the daily ones go by date.
    /// The Old* values are checked again inside the save transaction, so an entry changed meanwhile is not overwritten.
    /// </summary>
    public class CashMoveEdit
    {
        /// <summary>An entry added on the screen (inserted on save); its Old* values are empty.</summary>
        public bool IsNew { get; set; }
        /// <summary>New entry: the employee it is recorded under (DropPayout.EmployeeID).</summary>
        public int EmployeeID { get; set; }
        public string DropPayoutID { get; set; }
        public short Type { get; set; }
        public DateTime DateCreated { get; set; }
        public decimal OldAmount { get; set; }
        public decimal NewAmount { get; set; }
        public string OldReason { get; set; }
        public string NewReason { get; set; }
        public string OldDefineID { get; set; }
        public string NewDefineID { get; set; }
        public string OldComment { get; set; }
        public string NewComment { get; set; }
        public string OldRecipient { get; set; }
        public string NewRecipient { get; set; }

        public bool AmountChanged { get { return OldAmount != NewAmount; } }
        public bool ReasonChanged { get { return !string.Equals(OldDefineID ?? "", NewDefineID ?? "", StringComparison.OrdinalIgnoreCase) || (OldReason ?? "") != (NewReason ?? ""); } }
        public bool CommentChanged { get { return (OldComment ?? "") != (NewComment ?? ""); } }
        public bool RecipientChanged { get { return (OldRecipient ?? "") != (NewRecipient ?? ""); } }
        public bool Changed { get { return IsNew || AmountChanged || ReasonChanged || CommentChanged || RecipientChanged; } }

        /// <summary>POS DropPayout.Type: 3 = Cash In (PaidInOutDefine.TransID 1), 2 = Cash Out (TransID 2), 1 = old Cash Drop.</summary>
        public static string TypeName(short type)
        {
            return type == 3 ? "Cash In" : type == 2 ? "Cash Out" : type == 1 ? "Cash Drop" : "Type " + type;
        }

        /// <summary>The PaidInOutDefine.TransID whose reasons fit this type, or 0 when the reason cannot be changed.</summary>
        public static int ReasonTransID(short type)
        {
            return type == 3 ? 1 : type == 2 ? 2 : 0;
        }
    }

    /// <summary>An Open Price / Negative Price item added to a finished ticket.</summary>
    public class SpecialItemValues
    {
        public string SaleReceiptID { get; set; }
        public string SaleReceiptPaymentDetailID { get; set; }
        public string ItemID { get; set; }
        public string ItemName { get; set; }
        /// <summary>Signed line amount: positive for Open Price, negative for Negative Price items. No tax.</summary>
        public decimal Amount { get; set; }
    }

    public class ObjectValues
    {
        public object SaleReceiptDetailID { get; set; }
        public decimal Quantity { get; set; }
        public decimal ExtendedPrice { get; set; }

        // Partial-quantity refund (e.g. 2 of 3). When RefundPart < RefundWhole the row is split:
        // the original keeps the rest and the refunded share is saved as a new row.
        public decimal RefundQuantity { get; set; }
        public decimal RefundExtendedPrice { get; set; }
        public decimal RefundTaxAmount { get; set; }
        public decimal RefundPart { get; set; } = 1;
        public decimal RefundWhole { get; set; } = 1;
        public bool IsPartialRefund => RefundPart < RefundWhole;
    }

    public class RefundValues
    {
        public string SaleReceiptID { get; set; }
        public decimal AreaFeeAmount { get; set; }
        public decimal AreaFeeTaxAmount { get; set; }
        public decimal PartyServiceFeeAmount { get; set; }
        public decimal PartyServiceFeeTaxAmount { get; set; }
        public decimal AutoGratuityAmount { get; set; }
        public decimal AutoGratuityTaxAmount { get; set; }
        public decimal ServiceFee { get; set; }
        public decimal ServiceFeeTaxAmount { get; set; }
        public decimal SVCFeePaidAmount { get; set; }
        public decimal SVCFeeTaxPaidAmount { get; set; }
        public decimal CashDiscountPaidAmount { get; set; }
        public decimal CashDiscountTaxPaidAmount { get; set; }
    }

    public class ServiceChargeValues
    {
        public string SaleReceiptID { get; set; }
        public decimal AreaFeeAmount { get; set; }
        public decimal AreaFeeTaxAmount { get; set; }
        public decimal PartyServiceFeeAmount { get; set; }
        public decimal PartyServiceFeeTaxAmount { get; set; }
        public decimal AutoGratuityAmount { get; set; }
        public decimal AutoGratuityTaxAmount { get; set; }
        public decimal ServiceFee { get; set; }
        public decimal ServiceFeeTaxAmount { get; set; }
        public decimal SVCFeePaidAmount { get; set; }
        public decimal SVCFeeTaxPaidAmount { get; set; }
        public decimal CashDiscountPaidAmount { get; set; }
        public decimal CashDiscountTaxPaidAmount { get; set; }
    }
}
