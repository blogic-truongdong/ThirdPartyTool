namespace ThirdPartyTool.AdvancedFunctions
{
    partial class AdvancedFuntionView
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Component Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.pnlHeader = new System.Windows.Forms.Panel();
            this.lblTitle = new System.Windows.Forms.Label();
            this.lblSubtitle = new System.Windows.Forms.Label();
            this.pnlHeaderDivider = new System.Windows.Forms.Panel();
            this.flpContent = new System.Windows.Forms.FlowLayoutPanel();
            this.lblSectionTickets = new System.Windows.Forms.Label();
            this.btnCloseUnPaidTicket = new ThirdPartyTool.AdvancedFunctions.ActionCard();
            this.btnCloseOpenTickets = new ThirdPartyTool.AdvancedFunctions.ActionCard();
            this.btnClearTableStatus = new ThirdPartyTool.AdvancedFunctions.ActionCard();
            this.btnUpdateDSPTax = new ThirdPartyTool.AdvancedFunctions.ActionCard();
            this.btnCorrectDataStreamOrder = new ThirdPartyTool.AdvancedFunctions.ActionCard();
            this.lblSection7Shifts = new System.Windows.Forms.Label();
            this.btnSyncDataFor7Shifts = new ThirdPartyTool.AdvancedFunctions.ActionCard();
            this.btnSyncDataFor7Shifts_ClearTip = new ThirdPartyTool.AdvancedFunctions.ActionCard();
            this.btnClearSalesData7Shifts = new ThirdPartyTool.AdvancedFunctions.ActionCard();
            this.lblSectionDeveloper = new System.Windows.Forms.Label();
            this.btnTest = new ThirdPartyTool.AdvancedFunctions.ActionCard();
            this.pnlLoadingContainer = new System.Windows.Forms.Panel();
            this.btnCancelProcess = new System.Windows.Forms.Button();
            this.pnlLoading = new System.Windows.Forms.PictureBox();
            this.pnlHeader.SuspendLayout();
            this.flpContent.SuspendLayout();
            this.pnlLoadingContainer.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.pnlLoading)).BeginInit();
            this.SuspendLayout();
            //
            // pnlHeader
            //
            this.pnlHeader.BackColor = System.Drawing.Color.White;
            this.pnlHeader.Controls.Add(this.lblTitle);
            this.pnlHeader.Controls.Add(this.lblSubtitle);
            this.pnlHeader.Dock = System.Windows.Forms.DockStyle.Top;
            this.pnlHeader.Location = new System.Drawing.Point(0, 0);
            this.pnlHeader.Name = "pnlHeader";
            this.pnlHeader.Size = new System.Drawing.Size(837, 64);
            this.pnlHeader.TabIndex = 0;
            //
            // lblTitle
            //
            this.lblTitle.AutoSize = true;
            this.lblTitle.Font = new System.Drawing.Font("Roboto", 16F, System.Drawing.FontStyle.Bold);
            this.lblTitle.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(33)))), ((int)(((byte)(33)))), ((int)(((byte)(33)))));
            this.lblTitle.Location = new System.Drawing.Point(14, 12);
            this.lblTitle.Name = "lblTitle";
            this.lblTitle.Size = new System.Drawing.Size(105, 26);
            this.lblTitle.TabIndex = 0;
            this.lblTitle.Text = "Advanced";
            //
            // lblSubtitle
            //
            this.lblSubtitle.AutoSize = true;
            this.lblSubtitle.Font = new System.Drawing.Font("Roboto", 9.75F);
            this.lblSubtitle.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(117)))), ((int)(((byte)(117)))), ((int)(((byte)(117)))));
            this.lblSubtitle.Location = new System.Drawing.Point(17, 42);
            this.lblSubtitle.Name = "lblSubtitle";
            this.lblSubtitle.Size = new System.Drawing.Size(380, 16);
            this.lblSubtitle.TabIndex = 1;
            this.lblSubtitle.Text = "Maintenance tools that change store data directly. Use with care.";
            //
            // pnlHeaderDivider
            //
            this.pnlHeaderDivider.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(224)))), ((int)(((byte)(224)))), ((int)(((byte)(224)))));
            this.pnlHeaderDivider.Dock = System.Windows.Forms.DockStyle.Top;
            this.pnlHeaderDivider.Location = new System.Drawing.Point(0, 64);
            this.pnlHeaderDivider.Name = "pnlHeaderDivider";
            this.pnlHeaderDivider.Size = new System.Drawing.Size(837, 1);
            this.pnlHeaderDivider.TabIndex = 1;
            //
            // flpContent
            //
            this.flpContent.AutoScroll = true;
            this.flpContent.BackColor = System.Drawing.Color.White;
            this.flpContent.Controls.Add(this.lblSectionTickets);
            this.flpContent.Controls.Add(this.btnCloseUnPaidTicket);
            this.flpContent.Controls.Add(this.btnCloseOpenTickets);
            this.flpContent.Controls.Add(this.btnClearTableStatus);
            this.flpContent.Controls.Add(this.btnUpdateDSPTax);
            this.flpContent.Controls.Add(this.btnCorrectDataStreamOrder);
            this.flpContent.Controls.Add(this.lblSection7Shifts);
            this.flpContent.Controls.Add(this.btnSyncDataFor7Shifts);
            this.flpContent.Controls.Add(this.btnSyncDataFor7Shifts_ClearTip);
            this.flpContent.Controls.Add(this.btnClearSalesData7Shifts);
            this.flpContent.Controls.Add(this.lblSectionDeveloper);
            this.flpContent.Controls.Add(this.btnTest);
            this.flpContent.Dock = System.Windows.Forms.DockStyle.Fill;
            this.flpContent.FlowDirection = System.Windows.Forms.FlowDirection.TopDown;
            this.flpContent.Location = new System.Drawing.Point(0, 65);
            this.flpContent.Name = "flpContent";
            this.flpContent.Padding = new System.Windows.Forms.Padding(16, 4, 16, 16);
            this.flpContent.Size = new System.Drawing.Size(837, 663);
            this.flpContent.TabIndex = 2;
            this.flpContent.WrapContents = false;
            //
            // lblSectionTickets
            //
            this.lblSectionTickets.Font = new System.Drawing.Font("Roboto", 9F, System.Drawing.FontStyle.Bold);
            this.lblSectionTickets.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(117)))), ((int)(((byte)(117)))), ((int)(((byte)(117)))));
            this.lblSectionTickets.Margin = new System.Windows.Forms.Padding(0, 12, 0, 6);
            this.lblSectionTickets.Name = "lblSectionTickets";
            this.lblSectionTickets.Size = new System.Drawing.Size(640, 20);
            this.lblSectionTickets.TabIndex = 0;
            this.lblSectionTickets.Text = "TICKETS";
            this.lblSectionTickets.TextAlign = System.Drawing.ContentAlignment.BottomLeft;
            //
            // btnCloseUnPaidTicket
            //
            this.btnCloseUnPaidTicket.Description = "Close open tickets with no payment, created within a date range.";
            this.btnCloseUnPaidTicket.Margin = new System.Windows.Forms.Padding(0, 0, 0, 10);
            this.btnCloseUnPaidTicket.Name = "btnCloseUnPaidTicket";
            this.btnCloseUnPaidTicket.Size = new System.Drawing.Size(640, 72);
            this.btnCloseUnPaidTicket.TabIndex = 1;
            this.btnCloseUnPaidTicket.Text = "Close unpaid tickets by date range";
            this.btnCloseUnPaidTicket.Visible = false;
            //
            // btnCloseOpenTickets
            //
            this.btnCloseOpenTickets.Description = "Close unpaid open tickets (data kept). Option: dine-in tickets too, releasing their tables.";
            this.btnCloseOpenTickets.Margin = new System.Windows.Forms.Padding(0, 0, 0, 10);
            this.btnCloseOpenTickets.Name = "btnCloseOpenTickets";
            this.btnCloseOpenTickets.Size = new System.Drawing.Size(640, 72);
            this.btnCloseOpenTickets.TabIndex = 1;
            this.btnCloseOpenTickets.Text = "Close open tickets";
            //
            // btnClearTableStatus
            //
            this.btnClearTableStatus.Description = "Find tables by area and reset the ones that are stuck.";
            this.btnClearTableStatus.Margin = new System.Windows.Forms.Padding(0, 0, 0, 10);
            this.btnClearTableStatus.Name = "btnClearTableStatus";
            this.btnClearTableStatus.Size = new System.Drawing.Size(640, 72);
            this.btnClearTableStatus.TabIndex = 2;
            this.btnClearTableStatus.Text = "Clear table status";
            this.btnClearTableStatus.Visible = false;
            //
            // btnUpdateDSPTax
            //
            this.btnUpdateDSPTax.Description = "Recalculate the DSP tax on every Stream ticket.";
            this.btnUpdateDSPTax.Margin = new System.Windows.Forms.Padding(0, 0, 0, 10);
            this.btnUpdateDSPTax.Name = "btnUpdateDSPTax";
            this.btnUpdateDSPTax.Size = new System.Drawing.Size(640, 72);
            this.btnUpdateDSPTax.TabIndex = 3;
            this.btnUpdateDSPTax.Text = "Update DSP tax for all Stream tickets";
            this.btnUpdateDSPTax.Visible = false;
            //
            // btnCorrectDataStreamOrder
            //
            this.btnCorrectDataStreamOrder.Description = "Check the item line order on Stream tickets.";
            this.btnCorrectDataStreamOrder.Margin = new System.Windows.Forms.Padding(0, 0, 0, 10);
            this.btnCorrectDataStreamOrder.Name = "btnCorrectDataStreamOrder";
            this.btnCorrectDataStreamOrder.Size = new System.Drawing.Size(640, 72);
            this.btnCorrectDataStreamOrder.TabIndex = 4;
            this.btnCorrectDataStreamOrder.Text = "Correct Stream order data";
            //
            // lblSection7Shifts
            //
            this.lblSection7Shifts.Font = new System.Drawing.Font("Roboto", 9F, System.Drawing.FontStyle.Bold);
            this.lblSection7Shifts.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(117)))), ((int)(((byte)(117)))), ((int)(((byte)(117)))));
            this.lblSection7Shifts.Margin = new System.Windows.Forms.Padding(0, 12, 0, 6);
            this.lblSection7Shifts.Name = "lblSection7Shifts";
            this.lblSection7Shifts.Size = new System.Drawing.Size(640, 20);
            this.lblSection7Shifts.TabIndex = 5;
            this.lblSection7Shifts.Text = "7SHIFTS";
            this.lblSection7Shifts.TextAlign = System.Drawing.ContentAlignment.BottomLeft;
            //
            // btnSyncDataFor7Shifts
            //
            this.btnSyncDataFor7Shifts.Description = "Send sales data to 7shifts again for a date range.";
            this.btnSyncDataFor7Shifts.Margin = new System.Windows.Forms.Padding(0, 0, 0, 10);
            this.btnSyncDataFor7Shifts.Name = "btnSyncDataFor7Shifts";
            this.btnSyncDataFor7Shifts.Size = new System.Drawing.Size(640, 72);
            this.btnSyncDataFor7Shifts.TabIndex = 6;
            this.btnSyncDataFor7Shifts.Text = "Re-sync sales data";
            this.btnSyncDataFor7Shifts.Visible = false;
            //
            // btnSyncDataFor7Shifts_ClearTip
            //
            this.btnSyncDataFor7Shifts_ClearTip.Badge = "DEBUG";
            this.btnSyncDataFor7Shifts_ClearTip.Description = "Send sales data to 7shifts again with tips cleared.";
            this.btnSyncDataFor7Shifts_ClearTip.Margin = new System.Windows.Forms.Padding(0, 0, 0, 10);
            this.btnSyncDataFor7Shifts_ClearTip.Name = "btnSyncDataFor7Shifts_ClearTip";
            this.btnSyncDataFor7Shifts_ClearTip.Size = new System.Drawing.Size(640, 72);
            this.btnSyncDataFor7Shifts_ClearTip.TabIndex = 7;
            this.btnSyncDataFor7Shifts_ClearTip.Text = "Re-sync sales data – clear tip";
            this.btnSyncDataFor7Shifts_ClearTip.Visible = false;
            //
            // btnClearSalesData7Shifts
            //
            this.btnClearSalesData7Shifts.Description = "Remove the sales data sent to 7shifts for a date range.";
            this.btnClearSalesData7Shifts.Margin = new System.Windows.Forms.Padding(0, 0, 0, 10);
            this.btnClearSalesData7Shifts.Name = "btnClearSalesData7Shifts";
            this.btnClearSalesData7Shifts.Size = new System.Drawing.Size(640, 72);
            this.btnClearSalesData7Shifts.TabIndex = 8;
            this.btnClearSalesData7Shifts.Text = "Clear sales data";
            this.btnClearSalesData7Shifts.Visible = false;
            //
            // lblSectionDeveloper
            //
            this.lblSectionDeveloper.Font = new System.Drawing.Font("Roboto", 9F, System.Drawing.FontStyle.Bold);
            this.lblSectionDeveloper.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(117)))), ((int)(((byte)(117)))), ((int)(((byte)(117)))));
            this.lblSectionDeveloper.Margin = new System.Windows.Forms.Padding(0, 12, 0, 6);
            this.lblSectionDeveloper.Name = "lblSectionDeveloper";
            this.lblSectionDeveloper.Size = new System.Drawing.Size(640, 20);
            this.lblSectionDeveloper.TabIndex = 9;
            this.lblSectionDeveloper.Text = "DEVELOPER";
            this.lblSectionDeveloper.TextAlign = System.Drawing.ContentAlignment.BottomLeft;
            //
            // btnTest
            //
            this.btnTest.Badge = "DEBUG";
            this.btnTest.Description = "Pull 7shifts receipts for a fixed date range (test only).";
            this.btnTest.Margin = new System.Windows.Forms.Padding(0, 0, 0, 10);
            this.btnTest.Name = "btnTest";
            this.btnTest.Size = new System.Drawing.Size(640, 72);
            this.btnTest.TabIndex = 10;
            this.btnTest.Text = "Test";
            this.btnTest.Visible = false;
            //
            // pnlLoadingContainer
            //
            this.pnlLoadingContainer.Anchor = System.Windows.Forms.AnchorStyles.None;
            this.pnlLoadingContainer.BackColor = System.Drawing.Color.White;
            this.pnlLoadingContainer.Controls.Add(this.btnCancelProcess);
            this.pnlLoadingContainer.Controls.Add(this.pnlLoading);
            this.pnlLoadingContainer.Location = new System.Drawing.Point(318, 264);
            this.pnlLoadingContainer.Name = "pnlLoadingContainer";
            this.pnlLoadingContainer.Size = new System.Drawing.Size(200, 200);
            this.pnlLoadingContainer.TabIndex = 9;
            this.pnlLoadingContainer.Visible = false;
            //
            // btnCancelProcess
            //
            this.btnCancelProcess.BackColor = System.Drawing.Color.White;
            this.btnCancelProcess.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnCancelProcess.Font = new System.Drawing.Font("BLogic", 12F, System.Drawing.FontStyle.Bold);
            this.btnCancelProcess.ForeColor = System.Drawing.Color.Black;
            this.btnCancelProcess.Location = new System.Drawing.Point(25, 149);
            this.btnCancelProcess.Name = "btnCancelProcess";
            this.btnCancelProcess.Size = new System.Drawing.Size(150, 50);
            this.btnCancelProcess.TabIndex = 9;
            this.btnCancelProcess.Text = "Cancel";
            this.btnCancelProcess.UseVisualStyleBackColor = false;
            //
            // pnlLoading
            //
            this.pnlLoading.BackColor = System.Drawing.Color.White;
            this.pnlLoading.Image = global::ThirdPartyTool.Properties.Resources.loading51;
            this.pnlLoading.Location = new System.Drawing.Point(35, 1);
            this.pnlLoading.Name = "pnlLoading";
            this.pnlLoading.Size = new System.Drawing.Size(130, 130);
            this.pnlLoading.TabIndex = 8;
            this.pnlLoading.TabStop = false;
            //
            // AdvancedFuntionView
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.BackColor = System.Drawing.Color.White;
            this.Controls.Add(this.pnlLoadingContainer);
            this.Controls.Add(this.flpContent);
            this.Controls.Add(this.pnlHeaderDivider);
            this.Controls.Add(this.pnlHeader);
            this.Name = "AdvancedFuntionView";
            this.Size = new System.Drawing.Size(837, 728);
            this.pnlHeader.ResumeLayout(false);
            this.pnlHeader.PerformLayout();
            this.flpContent.ResumeLayout(false);
            this.pnlLoadingContainer.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)(this.pnlLoading)).EndInit();
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.Panel pnlHeader;
        private System.Windows.Forms.Label lblTitle;
        private System.Windows.Forms.Label lblSubtitle;
        private System.Windows.Forms.Panel pnlHeaderDivider;
        private System.Windows.Forms.FlowLayoutPanel flpContent;
        private System.Windows.Forms.Label lblSectionTickets;
        private System.Windows.Forms.Label lblSection7Shifts;
        private System.Windows.Forms.Label lblSectionDeveloper;
        public ActionCard btnCloseUnPaidTicket;
        public ActionCard btnCloseOpenTickets;
        public ActionCard btnClearTableStatus;
        public ActionCard btnSyncDataFor7Shifts;
        public ActionCard btnTest;
        private System.Windows.Forms.Panel pnlLoadingContainer;
        private System.Windows.Forms.Button btnCancelProcess;
        private System.Windows.Forms.PictureBox pnlLoading;
        public ActionCard btnSyncDataFor7Shifts_ClearTip;
        public ActionCard btnUpdateDSPTax;
        public ActionCard btnClearSalesData7Shifts;
        public ActionCard btnCorrectDataStreamOrder;
    }
}
