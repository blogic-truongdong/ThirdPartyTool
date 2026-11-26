using System;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using ThirdPartyTool.CustomControl;
using ThirdPartyTool.Dialog;

namespace ThirdPartyTool.Update
{
    /// <summary>
    /// "A new version is available" prompt, shown before the login screen. Update downloads, checks and
    /// installs the new files, then closes with OK (the caller starts the new exe). Later closes with
    /// Cancel; a failure closes with Abort and leaves the message in <see cref="Error"/>.
    /// Same look as <see cref="ConfirmDialogForm"/> (built in code, no designer file).
    /// </summary>
    public class UpdateDialogForm : Form
    {
        private static readonly Color TextDark = Color.FromArgb(33, 33, 33);
        private static readonly Color TextBody = Color.FromArgb(66, 66, 66);
        private static readonly Color Border = Color.FromArgb(189, 189, 189);
        private static readonly Color TrackColor = Color.FromArgb(232, 240, 254);

        private readonly UpdateManifest manifest;
        private readonly Panel surface = new Panel();
        private readonly Label lblTitle = new Label();
        private readonly Label lblMessage = new Label();
        private readonly BLabel_Rounded btnUpdate = new BLabel_Rounded();
        private readonly BLabel_Rounded btnLater = new BLabel_Rounded();
        private readonly Panel progressTrack = new Panel();
        private readonly Panel progressFill = new Panel();
        private bool busy;

        public string Error { get; private set; }

        public UpdateDialogForm(UpdateManifest manifest, Version current)
        {
            this.manifest = manifest;

            SuspendLayout();
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Border;
            FormBorderStyle = FormBorderStyle.None;
            Padding = new Padding(1);
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;   // shown before any other window of the tool
            TopMost = true;
            Text = "ThirdPartyTool update";

            surface.BackColor = Color.White;
            surface.Dock = DockStyle.Fill;

            lblTitle.Font = new Font("Roboto", 13F, FontStyle.Bold);
            lblTitle.ForeColor = TextDark;
            lblTitle.UseMnemonic = false;
            lblTitle.Text = manifest.Mandatory ? "Update required" : "Update available";

            lblMessage.Font = new Font("Roboto", 10.5F);
            lblMessage.ForeColor = TextBody;
            lblMessage.UseMnemonic = false;
            lblMessage.Text = BuildMessage(manifest, current);

            StyleButton(btnUpdate, "Update", primary: true);
            StyleButton(btnLater, manifest.Mandatory ? "Exit" : "Later", primary: false);

            progressTrack.BackColor = TrackColor;
            progressTrack.Visible = false;
            progressFill.BackColor = DialogLayout.Primary;
            progressFill.Dock = DockStyle.Left;
            progressFill.Width = 0;
            progressTrack.Controls.Add(progressFill);

            surface.Controls.Add(lblTitle);
            surface.Controls.Add(lblMessage);
            surface.Controls.Add(btnUpdate);
            surface.Controls.Add(btnLater);
            surface.Controls.Add(progressTrack);
            Controls.Add(surface);

            DialogLayout.Arrange(this, surface, lblTitle, lblMessage, DialogKind.Information, btnUpdate, btnLater);
            progressTrack.SetBounds(lblMessage.Left, btnUpdate.Top + (btnUpdate.Height - 8) / 2, lblMessage.Width, 8);
            ResumeLayout(false);

            btnUpdate.Click += BtnUpdate_Click;
            btnLater.Click += (s, e) => CloseWith(DialogResult.Cancel);

            // Esc = Later/Exit; ignored while the update is running. Enter does not start the update.
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape && !busy)
                    CloseWith(DialogResult.Cancel);
            };
            FormClosing += (s, e) =>
            {
                if (busy && e.CloseReason == CloseReason.UserClosing)
                    e.Cancel = true;
            };
        }

        public static string Format(Version version)
        {
            return version.Revision == 0 ? version.ToString(3) : version.ToString();
        }

        private static string BuildMessage(UpdateManifest manifest, Version current)
        {
            StringBuilder text = new StringBuilder();
            text.Append($"Version {Format(manifest.ParsedVersion)} is available. You are using {Format(current)}.");

            if (manifest.Notes.Count > 0)
            {
                text.AppendLine().AppendLine().Append("What's new:");
                foreach (string note in manifest.Notes)
                    text.AppendLine().Append("• ").Append(note);
            }

            text.AppendLine().AppendLine();
            text.Append(manifest.Mandatory
                ? "This update is required to keep using the tool. The tool closes and opens again after the update."
                : "The tool closes and opens again after the update.");
            return text.ToString();
        }

        private static void StyleButton(BLabel_Rounded button, string text, bool primary)
        {
            Color back = primary ? DialogLayout.Primary : Color.White;
            Color fore = primary ? Color.White : TextBody;
            button.BackColor = back;
            button.BackgroundColor = back;
            button.BorderColor = primary ? DialogLayout.Primary : Border;
            button.BorderRadius = 5;
            button.BorderSize = 1;
            button.Cursor = Cursors.Hand;
            button.Font = new Font("Roboto", 11F, FontStyle.Bold);
            button.ForeColor = fore;
            button.TextColor = fore;
            button.Size = new Size(100, 40);
            button.Text = text;
            button.TextAlign = ContentAlignment.MiddleCenter;
        }

        private async void BtnUpdate_Click(object sender, EventArgs e)
        {
            if (busy)
                return;
            busy = true;

            btnUpdate.Visible = false;
            btnLater.Visible = false;
            lblTitle.Text = $"Updating to {Format(manifest.ParsedVersion)}";
            ShowProgress(0);

            // One status line with the bar under it; the dialog shrinks to fit (top edge stays put).
            lblMessage.Height = 22;
            progressTrack.Top = Math.Max(lblMessage.Bottom + 14, 24 + 40 - progressTrack.Height);
            progressTrack.Visible = true;
            ClientSize = new Size(ClientSize.Width, progressTrack.Bottom + 28);

            try
            {
                Progress<int> progress = new Progress<int>(ShowProgress);
                string files = await AppUpdater.DownloadAsync(manifest, progress, CancellationToken.None);

                lblMessage.Text = "Installing...";
                lblMessage.Refresh();
                AppUpdater.Apply(files, AppUpdater.InstallDirectory);

                BLogicLogger.Info($"Update: installed version {manifest.Version} over {AppUpdater.CurrentVersion}.");
                busy = false;
                CloseWith(DialogResult.OK);
            }
            catch (Exception ex)
            {
                BLogicLogger.Error($"**** Update to version {manifest.Version} failed: {ex.Message}", ex);
                Error = ex is System.Net.Http.HttpRequestException || ex is System.Threading.Tasks.TaskCanceledException
                    ? "The update could not be downloaded. Check the internet connection and try again." + Environment.NewLine + ex.Message
                    : ex.Message;
                busy = false;
                CloseWith(DialogResult.Abort);
            }
        }

        private void ShowProgress(int percent)
        {
            percent = Math.Max(0, Math.Min(100, percent));
            lblMessage.Text = $"Downloading version {Format(manifest.ParsedVersion)}... {percent}%";
            progressFill.Width = progressTrack.Width * percent / 100;
        }

        private void CloseWith(DialogResult result)
        {
            DialogResult = result;
            Close();
        }
    }
}
