using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using ThirdPartyTool.Update;

namespace ThirdPartyTool
{
    internal static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (!CheckForUpdate(args))
                return;

            //Application.Run(new Form1());
            //return;

            //Icon appIcon = new Icon(Application.StartupPath + @"\Resources\Icon_BLogic_Tool.ico");

            LoginForm loginForm = new LoginForm();
            if (loginForm.ShowDialog() != DialogResult.OK)
            {
                Application.Exit();
                return;
            }

            // The databases are chosen on the login screen ("Change"); default BLogicPOS7 / Merchant.
            StartForm connectDatabaseForm = new StartForm(loginForm.PosDatabase, loginForm.MerchantDatabase);
            //connectDatabaseForm.Icon = appIcon;
            connectDatabaseForm.ShowDialog();

            Helper.BLOGICPOS7_Name = loginForm.PosDatabase;
            Helper.Merchant_Name = loginForm.MerchantDatabase;

            // Change history of this tool: dbo.UpdateToolAuditLog in the POS database (created here when missing).
            if (!string.IsNullOrWhiteSpace(Helper.BLOGICPOS7_Connection) && !AuditLog.EnsureTable(Helper.BLOGICPOS7_Connection))
            {
                new Dialog.InformationDialogForm($"The change history table ({AuditLog.TableName}) could not be created, so changes are only written to the log file." +
                    Environment.NewLine + AuditLog.LastError).ShowDialog();
            }

            HomeForm homeForm = new HomeForm();
            Helper.MainForm = homeForm;
            //homeForm.Icon = appIcon;
            Application.Run(homeForm);
        }

        /// <summary>
        /// Looks for a newer release on GitHub and offers to install it.
        /// Returns false when this process must end (the new version was started, or a required update was refused/failed).
        /// </summary>
        private static bool CheckForUpdate(string[] args)
        {
            AppUpdater.CleanupInBackground();

            if (!AppUpdater.IsEnabled(args))
                return true;

            Version current = AppUpdater.CurrentVersion;
            UpdateManifest manifest;
            try
            {
                // No window exists yet, so there is no UI synchronization context to deadlock on.
                manifest = Task.Run(() => AppUpdater.CheckAsync(current)).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                // Offline, GitHub unreachable, no release yet...: just use the installed version.
                BLogicLogger.Debug($"Update check skipped: {ex.Message}");
                return true;
            }

            if (manifest == null)
                return true;

            using (UpdateDialogForm dialog = new UpdateDialogForm(manifest, current))
            {
                DialogResult result = dialog.ShowDialog();
                if (result == DialogResult.OK)
                {
                    try
                    {
                        AppUpdater.StartNewVersion(current);
                        return false;
                    }
                    catch (Exception ex)
                    {
                        // The files are already replaced; the user only has to open the tool again.
                        BLogicLogger.Error("**** Update: could not start the new version.", ex);
                        new Dialog.InformationDialogForm("The update is installed. Please open the tool again.").ShowDialog();
                        return false;
                    }
                }

                if (result == DialogResult.Abort)
                    new Dialog.ErrorDialogForm("The update failed. The installed version was kept." + Environment.NewLine + dialog.Error).ShowDialog();
            }

            return !manifest.Mandatory;
        }
    }
}
