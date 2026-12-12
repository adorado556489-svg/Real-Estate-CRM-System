using RealEstate.desktop.Forms;
using RealEstate.desktop.Services;

namespace RealEstate.desktop;

static class Program
{
    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main()
    {
        // To customize application configuration such as set high DPI settings or default font,
        // see https://aka.ms/applicationconfiguration.
        ApplicationConfiguration.Initialize();

        TemporaryPreviewFileManager.CleanupStalePreviews();
        Application.ApplicationExit += (_, _) => TemporaryPreviewFileManager.CleanupOnApplicationExit();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => TemporaryPreviewFileManager.CleanupOnApplicationExit();

        var settings = ApiConnectionSettings.Load();
        var session = new UserSession();
        using var apiClient = new CrmApiClient(settings, session);

        try
        {
            while (true)
            {
                session.Clear();

                using var loginForm = new LoginForm(apiClient, session);
                if (loginForm.ShowDialog() != DialogResult.OK || !session.IsAuthenticated)
                {
                    session.Clear();
                    break;
                }

                var target = UserSession.DeterminePostLoginTarget(session);
                bool shouldRelogin;

                if (target == DesktopShellTarget.SuperAdmin)
                {
                    using var superAdminForm = new SuperAdminMainForm(apiClient, session);
                    Application.Run(superAdminForm);
                    shouldRelogin = superAdminForm.LogoutRequested;
                }
                else if (target == DesktopShellTarget.CompanyCrm)
                {
                    if (session.TenantDatabases.Count == 0)
                    {
                        MessageBox.Show(
                            "No active tenant database is available for your company. Contact your administrator.",
                            "RealEstate CRM",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        session.Clear();
                        continue;
                    }

                    if (session.RequiresDatabaseSelection || !session.ActiveCompanyDatabaseId.HasValue)
                    {
                        using var databaseDialog = new TenantDatabaseSelectionDialog(session);
                        if (databaseDialog.ShowDialog() != DialogResult.OK || !session.ActiveCompanyDatabaseId.HasValue)
                        {
                            session.Clear();
                            continue;
                        }
                    }

                    using var mainForm = new MainForm(apiClient, session);
                    Application.Run(mainForm);
                    shouldRelogin = mainForm.LogoutRequested;
                }
                else
                {
                    session.Clear();
                    continue;
                }

                session.Clear();
                TemporaryPreviewFileManager.CleanupOnLogout();

                if (!shouldRelogin)
                {
                    break;
                }
            }
        }
        finally
        {
            TemporaryPreviewFileManager.CleanupOnApplicationExit();
        }
    }
}
