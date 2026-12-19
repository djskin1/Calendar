using Calendar.Data;
using Calendar.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Identity.Client;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Calendar.Services
{
    public static class OutOfOfficeSyncService
    {
        private static readonly HttpClient Http =
            new(new HttpClientHandler
            {
                AllowAutoRedirect = false
            })
            {
                Timeout = TimeSpan.FromSeconds(30)
            };


        // =====================================================
        // SYNCHRONIZE SIGNED-IN MICROSOFT USER
        // =====================================================

        public static async Task SyncCurrentUserAsync(
            int userId,
            IntPtr parentWindowHandle,
            bool allowInteractive = true)
        {
            using CentralCalendarDbContext database = new();

            EntraConfiguration? configuration =
                await database.entraConfigurations
                    .AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == 1);

            if (configuration == null ||
                !configuration.IsEnabled ||
                !configuration.OooSyncEnabled)
            {
                return;
            }

            User? user =
                await database.Users
                    .AsNoTracking()
                    .SingleOrDefaultAsync(item =>
                        item.Id == userId &&
                        item.IsActive);

            if (user == null ||
                !Guid.TryParse(
                    user.EntraObjectId,
                    out Guid expectedId))
            {
                throw new UnauthorizedAccessException(
                    "Invalid Central Calendar user.");
            }

            string accessToken =
                await EntraAuthenticationService
                    .GetOutOfOfficeAccessTokenAsync(
                        parentWindowHandle,
                        allowInteractive);


            // VERIFY MICROSOFT ACCOUNT

            using HttpRequestMessage profileRequest = new(
                HttpMethod.Get,
                "https://graph.microsoft.com/v1.0/me?$select=id");

            profileRequest.Headers.Authorization =
                new AuthenticationHeaderValue(
                    "Bearer",
                    accessToken);

            using HttpResponseMessage profileResponse =
                await Http.SendAsync(profileRequest);

            profileResponse.EnsureSuccessStatusCode();

            using JsonDocument profile =
                JsonDocument.Parse(
                    await profileResponse.Content.ReadAsStringAsync());

            if (!Guid.TryParse(
                    profile.RootElement
                        .GetProperty("id")
                        .GetString(),
                    out Guid actualId) ||
                actualId != expectedId)
            {
                throw new UnauthorizedAccessException(
                    "Microsoft account does not match Calendar user.");
            }


            // READ AUTOMATIC REPLIES

            using HttpRequestMessage request = new(
                HttpMethod.Get,
                "https://graph.microsoft.com/v1.0/me/" +
                "mailboxSettings/automaticRepliesSetting");

            request.Headers.Authorization =
                new AuthenticationHeaderValue(
                    "Bearer",
                    accessToken);

            using HttpResponseMessage response =
                await Http.SendAsync(request);

            response.EnsureSuccessStatusCode();

            using JsonDocument document =
                JsonDocument.Parse(
                    await response.Content.ReadAsStringAsync());

            JsonElement settings =
                document.RootElement;

            string status =
                settings.GetProperty("status")
                    .GetString()?
                    .ToLowerInvariant() ?? "";

            if (status is not
                ("disabled" or "scheduled" or "alwaysenabled"))
            {
                throw new InvalidOperationException(
                    "Unknown Out of Office status.");
            }

            bool alwaysEnabled =
                status == "alwaysenabled";

            DateTime? startUtc = null;
            DateTime? endUtc = null;

            if (status == "scheduled")
            {
                startUtc = ReadGraphDateTime(
                    settings.GetProperty(
                        "scheduledStartDateTime"));

                endUtc = ReadGraphDateTime(
                    settings.GetProperty(
                        "scheduledEndDateTime"));

                if (endUtc <= startUtc)
                {
                    throw new InvalidOperationException(
                        "Invalid Out of Office period.");
                }
            }

            bool shouldDisplay =
                alwaysEnabled ||
                (
                    status == "scheduled" &&
                    endUtc.HasValue &&
                    endUtc.Value > DateTime.UtcNow
                );


            // LOAD DATABASE SNAPSHOT

            OutOfOfficeSnapshot? snapshot =
                await database.OutOfOfficeSnapshots
                    .SingleOrDefaultAsync(item =>
                        item.UserId == userId);


            // REMOVE DISABLED OR EXPIRED OOO

            if (!shouldDisplay)
            {
                if (snapshot != null)
                {
                    database.OutOfOfficeSnapshots.Remove(snapshot);

                    await database.SaveChangesAsync();
                }

                return;
            }


            // CREATE OR UPDATE SNAPSHOT

            if (snapshot == null)
            {
                snapshot = new OutOfOfficeSnapshot
                {
                    UserId = userId
                };

                database.OutOfOfficeSnapshots.Add(snapshot);
            }

            snapshot.IsAlwaysEnabled = alwaysEnabled;
            snapshot.StartUtc = startUtc;
            snapshot.EndUtc = endUtc;
            snapshot.LastCheckedUtc = DateTime.UtcNow;
            snapshot.Notes = null;

            if (configuration.OooImportNotes &&
                settings.TryGetProperty(
                    "internalReplyMessage",
                    out JsonElement message))
            {
                snapshot.Notes =
                    ConvertHtmlToText(message.GetString());
            }

            await database.SaveChangesAsync();
        }


        // =====================================================
        // FIND SERVER AUTHENTICATION
        // =====================================================

        public static string? FindServerAuthentication()
        {
#if DEBUG
            string? secret =
                Environment.GetEnvironmentVariable(
                    "CENTRALCALENDAR_CLIENT_SECRET");

            if (!string.IsNullOrWhiteSpace(secret))
            {
                return "client-secret";
            }
#endif

            return FindLocalCertificateThumbprint();
        }


        // =====================================================
        // FIND LOCAL SYNCHRONIZATION CERTIFICATE
        // =====================================================

        public static string? FindLocalCertificateThumbprint()
        {
            using X509Store store = new(
                StoreName.My,
                StoreLocation.CurrentUser);

            store.Open(OpenFlags.ReadOnly);

            using X509Certificate2? certificate =
                store.Certificates
                    .OfType<X509Certificate2>()
                    .Where(item =>
                        string.Equals(
                            item.Subject,
                            "CN=CentralCalendar",
                            StringComparison.OrdinalIgnoreCase) &&
                        item.HasPrivateKey &&
                        item.NotBefore <= DateTime.Now &&
                        item.NotAfter > DateTime.Now)
                    .OrderByDescending(item => item.NotBefore)
                    .FirstOrDefault();

            return certificate?.Thumbprint;
        }


        // =====================================================
        // PREVENT SIMULTANEOUS SYNCHRONIZATION
        // =====================================================

        private static FileStream? TryAcquireSyncLock()
        {
            string directory = Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "CentralCalendar");

            Directory.CreateDirectory(directory);

            try
            {
                return new FileStream(
                    Path.Combine(directory, "OooSync.lock"),
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None);
            }
            catch (IOException ex)
                when ((ex.HResult & 0xFFFF) is 32 or 33)
            {
                return null;
            }
        }


        // =====================================================
        // AUTOMATIC OUT OF OFFICE SYNCHRONIZATION
        // =====================================================

        public static async Task<int> RunScheduledAsync(
            string thumbprint,
            Action<string> log)
        {
            using FileStream? syncLock =
                TryAcquireSyncLock();

            if (syncLock == null)
            {
                return 0;
            }

            using CentralCalendarDbContext database = new();

            EntraConfiguration? configuration =
                await database.entraConfigurations
                    .SingleOrDefaultAsync(item => item.Id == 1);

            if (configuration == null ||
                !configuration.IsEnabled ||
                !configuration.OooSyncEnabled)
            {
                return 0;
            }

            DateTime now = DateTime.UtcNow;

            int interval = Math.Clamp(
                configuration.OooSyncIntervalMinutes,
                1,
                15);

            bool manualRequest =
                configuration.OooSyncRequestedUtc.HasValue &&
                (
                    !configuration.LastOooAttemptUtc.HasValue ||

                    configuration.OooSyncRequestedUtc.Value >
                    configuration.LastOooAttemptUtc.Value
                );

            bool intervalElapsed =
                !configuration.LastOooAttemptUtc.HasValue ||

                configuration.LastOooAttemptUtc.Value
                    .AddMinutes(interval) <= now;

            if (!manualRequest && !intervalElapsed)
            {
                return 0;
            }


            // REGISTER SYNCHRONIZATION ATTEMPT

            configuration.LastOooAttemptUtc = now;
            configuration.LastOooResult = null;

            await database.SaveChangesAsync();

            int result;

            try
            {
                log("Starting automatic OOO synchronization.");

                result = await SyncAllCoreAsync(
                    thumbprint,
                    configuration.OooImportNotes,
                    log);
            }
            catch (Exception ex)
            {
                log(
                    $"Synchronization failed: " +
                    $"{ex.GetType().Name}");

                result = 1;
            }


            // SAVE SYNCHRONIZATION RESULT

            configuration.LastOooResult = result;

            if (result == 0)
            {
                configuration.LastOooSuccessUtc =
                    DateTime.UtcNow;
            }

            await database.SaveChangesAsync();

            return result;
        }


        // =====================================================
        // MANUAL OUT OF OFFICE SYNCHRONIZATION
        // =====================================================

        public static async Task<int> SyncAllAsync(
            string thumbprint,
            bool shareNotes,
            Action<string> log)
        {
            using FileStream? syncLock =
                TryAcquireSyncLock();

            if (syncLock == null)
            {
                log("Synchronization already running.");

                return 2;
            }

            return await SyncAllCoreAsync(
                thumbprint,
                shareNotes,
                log);
        }


        // =====================================================
        // SYNCHRONIZE ALL EMPLOYEES
        // =====================================================

        private static async Task<int> SyncAllCoreAsync(
            string thumbprint,
            bool shareNotes,
            Action<string> log)
        {
            using CentralCalendarDbContext database = new();

            EntraConfiguration? configuration =
                await database.entraConfigurations
                    .AsNoTracking()
                    .FirstOrDefaultAsync(item => item.Id == 1);

            if (configuration == null ||
                !configuration.IsEnabled ||
                !Guid.TryParse(
                    configuration.TenantId,
                    out Guid tenantId) ||
                !Guid.TryParse(
                    configuration.ClientId,
                    out Guid clientId))
            {
                throw new InvalidOperationException(
                    "Microsoft Entra ID is not configured.");
            }


            // =================================================
            // SERVER AUTHENTICATION
            // =================================================

            bool useSecret =
                string.Equals(
                    thumbprint,
                    "client-secret",
                    StringComparison.Ordinal);

            var builder =
                ConfidentialClientApplicationBuilder
                    .Create(clientId.ToString())
                    .WithAuthority(
                        AzureCloudInstance.AzurePublic,
                        tenantId.ToString());

            bool machineCertificate =
                thumbprint.StartsWith(
                    "machine:",
                     StringComparison.OrdinalIgnoreCase);

            string certificateThumbprint =
                machineCertificate
                    ? thumbprint.Substring("machine:".Length)
                    : thumbprint;

            using X509Store? store =
                useSecret
                    ? null
                    : new X509Store(
                        StoreName.My,
                        machineCertificate
                            ? StoreLocation.LocalMachine
                            : StoreLocation.CurrentUser);

            store?.Open(OpenFlags.ReadOnly);

            using X509Certificate2? certificate =
                store == null
                    ? null
                    : store.Certificates
                        .Find(
                            X509FindType.FindByThumbprint,
                            certificateThumbprint.Replace(" ", ""),
                            validOnly: false)
                        .OfType<X509Certificate2>()
                        .FirstOrDefault(item =>
                            item.HasPrivateKey &&
                            item.NotBefore <= DateTime.Now &&
                            item.NotAfter > DateTime.Now);

            if (useSecret)
            {
#if DEBUG
                string? secret =
                    Environment.GetEnvironmentVariable(
                        "CENTRALCALENDAR_CLIENT_SECRET");

                if (string.IsNullOrWhiteSpace(secret))
                {
                    throw new InvalidOperationException(
                        "Synchronization secret is missing.");
                }

                builder.WithClientSecret(secret);
#else
                throw new InvalidOperationException(
                    "Development secret authentication " +
                    "is disabled in Release builds.");
#endif
            }
            else
            {
                builder.WithCertificate(
                    certificate ??
                    throw new InvalidOperationException(
                        "Central Calendar certificate not found."));
            }

            IConfidentialClientApplication application =
                builder.Build();


            // =================================================
            // LOAD ALL EMPLOYEES
            // =================================================

            List<User> users =
                await database.Users
                    .AsNoTracking()
                    .Where(user =>
                        user.IsActive &&
                        user.EntraObjectId != null)
                    .ToListAsync();

            log($"Synchronizing {users.Count} employees.");

            int successful = 0;
            int failed = 0;
            int outOfOffice = 0;


            // =================================================
            // MICROSOFT GRAPH SYNCHRONIZATION
            // =================================================

            foreach (User user in users)
            {
                try
                {
                    if (!Guid.TryParse(
                            user.EntraObjectId,
                            out Guid objectId))
                    {
                        failed++;

                        continue;
                    }


                    // ACQUIRE APPLICATION ACCESS TOKEN

                    AuthenticationResult token =
                        await application
                            .AcquireTokenForClient(
                                new[]
                                {
                                    "https://graph.microsoft.com/.default"
                                })
                            .ExecuteAsync();


                    // READ EMPLOYEE MAILBOX SETTINGS

                    string endpoint =
                        "https://graph.microsoft.com/v1.0/users/" +
                        $"{objectId:D}/mailboxSettings/" +
                        "automaticRepliesSetting";

                    using HttpRequestMessage request =
                        new(HttpMethod.Get, endpoint);

                    request.Headers.Authorization =
                        new AuthenticationHeaderValue(
                            "Bearer",
                            token.AccessToken);

                    using HttpResponseMessage response =
                        await Http.SendAsync(request);


                    // HANDLE GRAPH THROTTLING

                    if ((int)response.StatusCode is 429 or 503)
                    {
                        log(
                            "Microsoft Graph temporarily unavailable.");

                        return 2;
                    }


                    // HANDLE GRAPH ERRORS

                    if (!response.IsSuccessStatusCode)
                    {
                        log(
                            $"User {user.Id}: HTTP " +
                            $"{(int)response.StatusCode}");

                        failed++;

                        continue;
                    }


                    // READ OUT OF OFFICE STATUS

                    using JsonDocument document =
                        JsonDocument.Parse(
                            await response.Content
                                .ReadAsStringAsync());

                    JsonElement settings =
                        document.RootElement;

                    string status =
                        settings.GetProperty("status")
                            .GetString()?
                            .ToLowerInvariant() ?? "";

                    if (status is not
                        ("disabled" or "scheduled" or "alwaysenabled"))
                    {
                        throw new InvalidOperationException(
                            "Unknown Out of Office status.");
                    }

                    bool alwaysEnabled =
                        status == "alwaysenabled";

                    DateTime? startUtc = null;
                    DateTime? endUtc = null;


                    // READ SCHEDULED OUT OF OFFICE PERIOD

                    if (status == "scheduled")
                    {
                        startUtc =
                            ReadGraphDateTime(
                                settings.GetProperty(
                                    "scheduledStartDateTime"));

                        endUtc =
                            ReadGraphDateTime(
                                settings.GetProperty(
                                    "scheduledEndDateTime"));

                        if (endUtc <= startUtc)
                        {
                            throw new InvalidOperationException(
                                "Invalid Out of Office period.");
                        }
                    }


                    // INCLUDE CURRENT AND FUTURE OOO

                    bool shouldDisplay =
                        alwaysEnabled ||
                        (
                            status == "scheduled" &&
                            endUtc.HasValue &&
                            endUtc.Value > DateTime.UtcNow
                        );


                    // =========================================
                    // UPDATE DATABASE
                    // =========================================

                    using CentralCalendarDbContext syncDatabase =
                        new();

                    OutOfOfficeSnapshot? snapshot =
                        await syncDatabase.OutOfOfficeSnapshots
                            .SingleOrDefaultAsync(item =>
                                item.UserId == user.Id);


                    // =========================================
                    // REMOVE DISABLED OR EXPIRED OUT OF OFFICE
                    // =========================================

                    if (!shouldDisplay)
                    {
                        if (snapshot != null)
                        {
                            syncDatabase.OutOfOfficeSnapshots
                                .Remove(snapshot);

                            await syncDatabase.SaveChangesAsync();
                        }

                        log($"User {user.Id}: OOO disabled");

                        successful++;

                        continue;
                    }


                    // =========================================
                    // CREATE OUT OF OFFICE SNAPSHOT
                    // =========================================

                    if (snapshot == null)
                    {
                        snapshot = new OutOfOfficeSnapshot
                        {
                            UserId = user.Id
                        };

                        syncDatabase.OutOfOfficeSnapshots
                            .Add(snapshot);
                    }


                    // =========================================
                    // UPDATE OUT OF OFFICE SNAPSHOT
                    // =========================================

                    snapshot.IsAlwaysEnabled =
                        alwaysEnabled;

                    snapshot.StartUtc =
                        startUtc;

                    snapshot.EndUtc =
                        endUtc;

                    snapshot.LastCheckedUtc =
                        DateTime.UtcNow;

                    snapshot.Notes = null;


                    // =========================================
                    // IMPORT OUT OF OFFICE MESSAGE
                    // =========================================

                    if (shareNotes &&
                        settings.TryGetProperty(
                            "internalReplyMessage",
                            out JsonElement message))
                    {
                        snapshot.Notes =
                            ConvertHtmlToText(
                                message.GetString());
                    }


                    // =========================================
                    // SAVE DATABASE CHANGES
                    // =========================================

                    await syncDatabase.SaveChangesAsync();

                    log($"User {user.Id}: OOO synchronized");

                    successful++;
                    outOfOffice++;
                }
                catch (Exception ex)
                {
                    log(
                        $"User {user.Id}: " +
                        $"{ex.GetType().Name}");

                    failed++;
                }
            }


            // =================================================
            // SYNCHRONIZATION SUMMARY
            // =================================================

            log("Synchronization completed.");

            log($"Successful: {successful}");

            log($"Out of Office: {outOfOffice}");

            log($"Failed: {failed}");

            return failed == 0 ? 0 : 2;
        }


        // =====================================================
        // CONVERT GRAPH DATE TO UTC
        // =====================================================

        private static DateTime ReadGraphDateTime(
            JsonElement element)
        {
            string dateTime =
                element.GetProperty("dateTime")
                    .GetString() ?? "";

            string timeZone =
                element.GetProperty("timeZone")
                    .GetString() ?? "";

            if (Regex.IsMatch(
                    dateTime,
                    @"(?:Z|[+-]\d{2}:\d{2})$",
                    RegexOptions.IgnoreCase))
            {
                return DateTimeOffset.Parse(
                        dateTime,
                        CultureInfo.InvariantCulture)
                    .UtcDateTime;
            }

            DateTime localTime =
                DateTime.Parse(
                    dateTime,
                    CultureInfo.InvariantCulture);

            TimeZoneInfo zone =
                TimeZoneInfo.FindSystemTimeZoneById(
                    timeZone);

            return TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(
                    localTime,
                    DateTimeKind.Unspecified),
                zone);
        }


        // =====================================================
        // CONVERT HTML TO READABLE NOTES
        // =====================================================

        private static string? ConvertHtmlToText(
            string? html)
        {
            if (string.IsNullOrWhiteSpace(html))
            {
                return null;
            }

            html = Regex.Replace(
                html,
                @"<(script|style)\b[^>]*>.*?</\1\s*>",
                "",
                RegexOptions.IgnoreCase |
                RegexOptions.Singleline,
                TimeSpan.FromSeconds(2));

            html = Regex.Replace(
                html,
                @"\r\n|\r|\n",
                "");

            html = Regex.Replace(
                html,
                @"<br\s*/?>|</div\s*>|</p\s*>",
                Environment.NewLine,
                RegexOptions.IgnoreCase,
                TimeSpan.FromSeconds(2));

            string text =
                Regex.Replace(
                    html,
                    @"<[^>]*>",
                    "",
                    RegexOptions.None,
                    TimeSpan.FromSeconds(2));

            text =
                WebUtility.HtmlDecode(text)
                    .Replace('\u00A0', ' ')
                    .Trim();

            text = Regex.Replace(
                text,
                @"(\r?\n[ \t]*){3,}",
                Environment.NewLine +
                Environment.NewLine);

            return string.IsNullOrWhiteSpace(text)
                ? null
                : text;
        }
    }
}