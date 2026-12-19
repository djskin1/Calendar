using Calendar.Data;
using Calendar.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;

namespace Calendar.Services
{
    public static class EntraAuthenticationService
    {
        private static IPublicClientApplication? _application;

        private static string? _configuredClientId;
        private static string? _configuredTenantId;

        private static IntPtr _parentWindowHandle;
        private static IAccount? _signedInAccount;


        // =====================================================
        // GRAPH PERMISSIONS
        // =====================================================

        private static readonly string[] SignInScopes =
        {
            "User.Read"
        };

        private static readonly string[] UserSyncScopes =
        {
            "User.Read.All"
        };

        private static readonly string[] GroupSyncScopes =
        {
            "Group.Read.All"
        };

        // =====================================================
        // USER SIGN-IN
        // =====================================================

        public static async Task<string> GetSignInAccessTokenAsync(
            IntPtr parentWindowHandle,
        bool rememberSignIn = false)
        {
            return await AcquireAccessTokenAsync(
                parentWindowHandle,

                rememberSignIn
                    ? new[] { "User.Read", "MailboxSettings.ReadWrite" }
                    : SignInScopes,

                rememberSignIn: rememberSignIn);
        }

        public static async Task<string?>
    TryGetWindowsSsoAccessTokenAsync(
        IntPtr parentWindowHandle)
        {
            using CentralCalendarDbContext database = new();

            var configuration =
                await database.entraConfigurations
                    .AsNoTracking()
                    .FirstOrDefaultAsync(item => item.Id == 1);

            if (configuration == null ||
                !configuration.IsEnabled ||
                !configuration.SsoEnabled)
            {
                return null;
            }

            if (!Guid.TryParse(
                    configuration.ClientId,
                    out Guid clientId) ||
                !Guid.TryParse(
                    configuration.TenantId,
                    out Guid tenantId))
            {
                return null;
            }

            WindowsJoinInformation joinInformation =
                await WindowsJoinService
                    .GetJoinInformationAsync();

            bool ssoAllowed =
                joinInformation.JoinType switch
                {
                    WindowsJoinType.DomainJoined =>
                        configuration.SsoDomainJoinedEnabled,

                    WindowsJoinType.EntraJoined =>
                        configuration.SsoEntraJoinedEnabled,

                    WindowsJoinType.HybridJoined =>
                        configuration.SsoHybridJoinedEnabled,

                    _ => false
                };

            if (!ssoAllowed)
            {
                return null;
            }

            // Validate the device tenant for Entra joined devices.

            if (joinInformation.EntraJoined)
            {
                if (!Guid.TryParse(
                        joinInformation.TenantId,
                        out Guid deviceTenantId) ||
                    deviceTenantId != tenantId)
                {
                    return null;
                }
            }

            _parentWindowHandle = parentWindowHandle;

            EnsureApplication(
                clientId.ToString(),
                tenantId.ToString());

            IPublicClientApplication application =
                _application!;

            try
            {
                AuthenticationResult result =
                    await application
                        .AcquireTokenSilent(
                            SignInScopes,
                            PublicClientApplication
                                .OperatingSystemAccount)
                        .ExecuteAsync();

                if (!Guid.TryParse(
                        result.TenantId,
                        out Guid authenticatedTenantId) ||
                    authenticatedTenantId != tenantId ||
                    result.Account == null)
                {
                    return null;
                }

                _signedInAccount = result.Account;

                return result.AccessToken;
            }
            catch (MsalException ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Windows SSO: {ex.ErrorCode}");

                return null;
            }
        }

        public static async Task<string> GetOutOfOfficeAccessTokenAsync(
            IntPtr parentWindowHandle,
            bool allowInteractive = true)
        {
            return await AcquireAccessTokenAsync(
                parentWindowHandle,
                new[]
                {
            "User.Read",
            "MailboxSettings.ReadWrite"
                },
                useSignedInAccount: true,
                allowInteractive: allowInteractive);
        }


        // =====================================================
        // USER SYNCHRONIZATION
        // =====================================================

        public static async Task<string> GetUserSyncAccessTokenAsync(
            IntPtr parentWindowHandle)
        {
            return await AcquireAccessTokenAsync(
                parentWindowHandle,
                UserSyncScopes);
        }


        // =====================================================
        // GROUP SYNCHRONIZATION
        // =====================================================

        public static async Task<string> GetGraphAccessTokenAsync(
            IntPtr parentWindowHandle)
        {
            return await AcquireAccessTokenAsync(
                parentWindowHandle,
                GroupSyncScopes);
        }


        // =====================================================
        // AUTHENTICATION
        // =====================================================

        private static async Task<string> AcquireAccessTokenAsync(
            IntPtr parentWindowHandle,
            string[] scopes,
            bool rememberSignIn = false,
            bool useSignedInAccount = false,
            bool allowInteractive = true)
        {
            using CentralCalendarDbContext database = new();

            var configuration =
                await database.entraConfigurations
                    .AsNoTracking()
                    .FirstOrDefaultAsync(item => item.Id == 1);

            if (configuration == null ||
                !configuration.IsEnabled)
            {
                throw new InvalidOperationException(
                    LocalizationService.Get("EntraNotConfigured"));
            }

            if (!Guid.TryParse(configuration.ClientId, out Guid clientId) ||
                !Guid.TryParse(configuration.TenantId, out Guid tenantId))
            {
                throw new InvalidOperationException(
                    LocalizationService.Get(
                        "EntraConfigurationIncomplete"));
            }

            _parentWindowHandle = parentWindowHandle;

            EnsureApplication(
                clientId.ToString(),
                tenantId.ToString());

            IPublicClientApplication application = _application!;

            AuthenticationResult result;

            if (useSignedInAccount)
            {
                IAccount account = _signedInAccount
                    ?? throw new UnauthorizedAccessException(
                        "Sign in to Central Calendar again.");

                try
                {
                    // Reuse the authenticated Microsoft account.

                    result = await application
                        .AcquireTokenSilent(scopes, account)
                        .ExecuteAsync();
                }
                catch (MsalUiRequiredException ex)
                when (allowInteractive)
                {
                    // Only authenticate again when Microsoft requires it.

                    var request = application
                        .AcquireTokenInteractive(scopes)
                        .WithAccount(account)
                        .WithParentActivityOrWindow(parentWindowHandle);

                    if (!string.IsNullOrWhiteSpace(ex.Claims))
                    {
                        request = request.WithClaims(ex.Claims);
                    }

                    result = await request.ExecuteAsync();
                }

                if (!string.Equals(
                        result.Account?.HomeAccountId.Identifier,
                        account.HomeAccountId.Identifier,
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new UnauthorizedAccessException(
                        "The Microsoft account does not match " +
                        "the signed-in Central Calendar account.");
                }
            }
            else
            {
                // Initial login or administrator connection test.

                result = await application
                    .AcquireTokenInteractive(scopes)
                    .WithParentActivityOrWindow(parentWindowHandle)
                    .WithPrompt(Prompt.SelectAccount)
                    .ExecuteAsync();
            }

            if (!Guid.TryParse(
                    result.TenantId,
                    out Guid authenticatedTenant) ||
                authenticatedTenant != tenantId)
            {
                throw new UnauthorizedAccessException(
                    "The authenticated account belongs " +
                    "to a different tenant.");
            }

            if (rememberSignIn)
            {
                _signedInAccount = result.Account;
            }

            return result.AccessToken;
        }


        // =====================================================
        // DEFAULT WINDOW HANDLE
        // =====================================================

        public static async Task<string> GetGraphAccessTokenAsync()
        {
            IntPtr parentWindowHandle = IntPtr.Zero;

            if (System.Windows.Application.Current?.MainWindow
                is System.Windows.Window mainWindow)
            {
                parentWindowHandle =
                    new System.Windows.Interop.WindowInteropHelper(
                        mainWindow).Handle;
            }

            return await GetGraphAccessTokenAsync(
                parentWindowHandle);
        }


        // =====================================================
        // APPLICATION CONFIGURATION
        // =====================================================

        private static void EnsureApplication(
            string clientId,
            string tenantId)
        {
            if (_application != null &&
                string.Equals(
                    _configuredClientId,
                    clientId,
                    StringComparison.OrdinalIgnoreCase) &&
                string.Equals(
                    _configuredTenantId,
                    tenantId,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            BrokerOptions brokerOptions =
                new(BrokerOptions.OperatingSystems.Windows)
                {
                    Title = "Central Calendar"
                };

            _signedInAccount = null;

            _application =
                PublicClientApplicationBuilder
                    .Create(clientId)
                    .WithAuthority(
                        AzureCloudInstance.AzurePublic,
                        tenantId)
                    .WithDefaultRedirectUri()
                    .WithParentActivityOrWindow(
                        () => _parentWindowHandle)
                    .WithBroker(brokerOptions)
                    .Build();

            _configuredClientId = clientId;
            _configuredTenantId = tenantId;
        }
    }
}