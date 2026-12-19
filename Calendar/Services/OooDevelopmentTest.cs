using Calendar.Data;
using Calendar.Models;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace Calendar.Services
{
    public static class OooDevelopmentTest
    {
        private const bool EnableHomeTest = true;

        private static int _cycle;

        private static readonly string[] TestIds =
        {
            "10000000-0000-0000-0000-000000000001",
            "10000000-0000-0000-0000-000000000002",
            "10000000-0000-0000-0000-000000000003"
        };

        public static bool Enabled
        {
            get
            {
#if DEBUG
                return EnableHomeTest &&
                    Environment.MachineName.Equals(
                        "DJSKIN-PC",
                        StringComparison.OrdinalIgnoreCase);
#else
                return false;
#endif
            }
        }

        public static async Task InitializeAsync()
        {
            if (!Enabled)
                return;

            using CentralCalendarDbContext database = new();

            await database.Database.MigrateAsync();

            bool firstRun =
                !await database.Users.AnyAsync();

            for (int i = 0; i < TestIds.Length; i++)
            {
                string objectId = TestIds[i];

                bool exists = await database.Users.AnyAsync(
                    user => user.EntraObjectId == objectId);

                if (exists)
                    continue;

                database.Users.Add(new User
                {
                    DisplayName = $"TEST Employee {i + 1}",
                    EntraObjectId = objectId,
                    IsActive = true,
                    IsVisibleInCalendar = true
                });
            }

            if (firstRun)
            {
                var configuration =
                    await database.entraConfigurations
                        .SingleAsync(item => item.Id == 1);

                configuration.IsEnabled = true;
                configuration.OooSyncEnabled = true;
                configuration.OooImportNotes = true;
                configuration.OooSyncIntervalMinutes = 1;

                configuration.TenantId =
                    "20000000-0000-0000-0000-000000000001";

                configuration.ClientId =
                    "20000000-0000-0000-0000-000000000002";

                configuration.LastOooAttemptUtc = null;
                configuration.LastOooSuccessUtc = null;
                configuration.LastOooResult = null;

                var branding =
                    await database.ApplicationBranding
                        .SingleAsync(item => item.Id == 1);

                branding.CompanyName =
                    "Central Calendar - TEST";
            }

            await database.SaveChangesAsync();
        }

        public static int BeginCycle()
        {
            return Interlocked.Increment(ref _cycle);
        }

        public static HttpResponseMessage GetResponse(
            User user,
            int cycle)
        {
            if (!Enabled)
            {
                throw new InvalidOperationException(
                    "Test mode is disabled.");
            }

            int index = Array.IndexOf(
                TestIds,
                user.EntraObjectId);

            if (index < 0)
            {
                return new HttpResponseMessage(
                    HttpStatusCode.NotFound);
            }

            DateTime nextWorkDay =
                DateTime.Today.AddDays(1);

            while (nextWorkDay.DayOfWeek is
                DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                nextWorkDay = nextWorkDay.AddDays(1);
            }

            bool active = index switch
            {
                0 => true,
                1 => cycle % 2 == 1,
                2 => cycle % 2 == 0,
                _ => false
            };

            DateTime start = index == 0
                ? nextWorkDay
                : DateTime.Today;

            DateTime end = nextWorkDay.AddDays(3);

            string json = JsonSerializer.Serialize(new
            {
                status = active
                    ? "scheduled"
                    : "disabled",

                scheduledStartDateTime = new
                {
                    dateTime = start
                        .ToUniversalTime()
                        .ToString("O"),

                    timeZone = "UTC"
                },

                scheduledEndDateTime = new
                {
                    dateTime = end
                        .ToUniversalTime()
                        .ToString("O"),

                    timeZone = "UTC"
                },

                internalReplyMessage =
                    $"<html><body>TEST OOO - Cycle {cycle}</body></html>"
            });

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    json,
                    Encoding.UTF8,
                    "application/json")
            };
        }
    }
}