using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Calendar.Services
{
    public static class OutOfOfficeService
    {
        private const string GraphUrl =
            "https://graph.microsoft.com/v1.0";

        private static readonly HttpClient Http =
            new(new HttpClientHandler
            {
                AllowAutoRedirect = false
            })
            {
                Timeout = TimeSpan.FromSeconds(30)
            };


        // =====================================================
        // STATUS CONFIGURATION
        // =====================================================

        public static bool RequiresOutOfOffice(string code)
        {
            return code is
                "HO/AB" or
                "OF/AB" or
                "CONG" or
                "MEET" or
                "MV" or
                "ABS" or
                "MF" or
                "OPT";
        }

        public static bool RequiresDepartureTime(string code)
        {
            return code is "HO/AB" or "OF/AB";
        }


        // =====================================================
        // APPLY OUT OF OFFICE
        // =====================================================

        public static async Task<string> ApplyAsync(
            IntPtr parentWindowHandle,
            string expectedEntraObjectId,
            string statusCode,
            DateTime selectedDate,
            DateTime? startUtc,
            DateTime? endUtc,
            string? notes,
            Func<bool> confirmReplacement)
        {
            bool isOffice = statusCode == "OFFI";

            if (!isOffice &&
                !RequiresOutOfOffice(statusCode))
            {
                return "NoChange";
            }

            // Do not disable today's OOO for a future
            // or historical Office entry.

            if (isOffice &&
                selectedDate.Date != DateTime.Today)
            {
                return "OfficeNotToday";
            }

            // Historical absence entries must not
            // activate automatic replies.

            if (!isOffice)
            {
                if (startUtc == null ||
                    endUtc == null ||
                    endUtc <= startUtc)
                {
                    throw new InvalidOperationException(
                        "Invalid Out of Office period.");
                }

                if (endUtc.Value <= DateTime.UtcNow)
                {
                    return "PeriodExpired";
                }
            }


            // =============================================
            // AUTHENTICATE
            // =============================================

            if (!Guid.TryParse(
                expectedEntraObjectId,
                out Guid expectedId))
            {
                throw new UnauthorizedAccessException(
                    "Invalid Central Calendar identity.");
            }

            string accessToken =
                await EntraAuthenticationService
                    .GetOutOfOfficeAccessTokenAsync(
                        parentWindowHandle);


            // =============================================
            // VERIFY MICROSOFT ACCOUNT
            // =============================================

            using JsonDocument profile =
                await GetAsync(
                    "/me?$select=id",
                    accessToken);

            string? actualObjectId =
                profile.RootElement
                    .GetProperty("id")
                    .GetString();

            if (!Guid.TryParse(
                    actualObjectId,
                    out Guid actualId) ||
                actualId != expectedId)
            {
                throw new UnauthorizedAccessException(
                    "Select the same Microsoft account " +
                    "that is signed in to Central Calendar.");
            }


            // =============================================
            // READ CURRENT AUTOMATIC REPLIES
            // =============================================

            using JsonDocument current =
                await GetAsync(
                    "/me/mailboxSettings/automaticRepliesSetting",
                    accessToken);

            JsonElement settings =
                current.RootElement;

            string currentStatus =
                settings.GetProperty("status")
                    .GetString()?
                    .ToLowerInvariant() ?? "";

            DateTime nowUtc = DateTime.UtcNow;

            DateTime? currentStartUtc = null;
            DateTime? currentEndUtc = null;

            if (currentStatus == "scheduled")
            {
                currentStartUtc =
                    ReadGraphDateTime(
                        settings.GetProperty(
                            "scheduledStartDateTime"));

                currentEndUtc =
                    ReadGraphDateTime(
                        settings.GetProperty(
                            "scheduledEndDateTime"));
            }

            bool hasExistingConfiguration =
                currentStatus == "alwaysenabled" ||
                (
                    currentStatus == "scheduled" &&
                    currentEndUtc.HasValue &&
                    currentEndUtc.Value > nowUtc
                );

            if (currentStatus is not
                ("disabled" or "scheduled" or "alwaysenabled"))
            {
                throw new InvalidOperationException(
                    "Unknown automatic reply status.");
            }


            // =============================================
            // OFFICE: DISABLE AUTOMATIC REPLIES
            // =============================================

            if (isOffice)
            {
                if (!hasExistingConfiguration)
                {
                    return "NoChange";
                }

                DateTime todayStartUtc =
                    DateTime.Today.ToUniversalTime();

                DateTime tomorrowStartUtc =
                    DateTime.Today.AddDays(1)
                        .ToUniversalTime();

                if (currentStatus == "scheduled" &&
                    (
                        currentStartUtc!.Value >= tomorrowStartUtc ||
                        currentEndUtc!.Value <= todayStartUtc
                    ))
                {
                    // Preserve unrelated future periods.

                    return "NoChange";
                }

                // Ask before cancelling an existing
                // manually configured OOO period.

                if (!confirmReplacement())
                {
                    return "Cancelled";
                }

                await PatchAsync(
                    new
                    {
                        automaticRepliesSetting = new
                        {
                            status = "disabled"
                        }
                    },
                    accessToken);

                return "Disabled";
            }


            // =============================================
            // PROTECT EXISTING OOO CONFIGURATION
            // =============================================

            if (hasExistingConfiguration &&
                !confirmReplacement())
            {
                return "Cancelled";
            }


            // =============================================
            // CREATE AUTOMATIC REPLY MESSAGE
            // =============================================

            string message =
                string.IsNullOrWhiteSpace(notes)
                    ? "Thank you for your message.\n\n" +
                      "I am currently out of the office " +
                      "and will respond upon my return.\n\n" +
                      "Kind regards"
                    : notes.Trim();

            // Treat Notes as plain text, not executable HTML.

            string html =
                "<html><body>" +
                WebUtility.HtmlEncode(message)
                    .Replace("\r\n", "\n")
                    .Replace("\n", "<br>") +
                "</body></html>";


            // =============================================
            // SCHEDULE AUTOMATIC REPLIES
            // =============================================

            await PatchAsync(
                new
                {
                    automaticRepliesSetting = new
                    {
                        status = "scheduled",

                        externalAudience = "all",

                        internalReplyMessage = html,

                        externalReplyMessage =
                            "<html><body>" +
                            "Thank you for your message.<br><br>" +
                            "I am currently out of the office and will " +
                            "respond upon my return.<br><br>" +
                            "Kind regards" +
                            "</body></html>",

                        scheduledStartDateTime = new
                        {
                            dateTime = FormatUtc(
                                startUtc!.Value),

                            timeZone = "UTC"
                        },

                        scheduledEndDateTime = new
                        {
                            dateTime = FormatUtc(
                                endUtc!.Value),

                            timeZone = "UTC"
                        }
                    }
                },
                accessToken);

            return "Scheduled";
        }


        // =====================================================
        // DATE AND TIME
        // =====================================================

        private static string FormatUtc(DateTime dateTime)
        {
            return dateTime.ToUniversalTime()
                .ToString(
                    "yyyy-MM-ddTHH:mm:ss",
                    CultureInfo.InvariantCulture);
        }

        private static DateTime ReadGraphDateTime(
            JsonElement element)
        {
            string dateTime =
                element.GetProperty("dateTime")
                    .GetString() ?? "";

            string timeZone =
                element.GetProperty("timeZone")
                    .GetString() ?? "";

            DateTime value =
                DateTime.Parse(
                    dateTime,
                    CultureInfo.InvariantCulture);

            TimeZoneInfo zone =
                TimeZoneInfo.FindSystemTimeZoneById(
                    timeZone);

            return TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(
                    value,
                    DateTimeKind.Unspecified),
                zone);
        }


        // =====================================================
        // GRAPH GET
        // =====================================================

        private static async Task<JsonDocument> GetAsync(
            string endpoint,
            string accessToken)
        {
            using HttpRequestMessage request =
                new(
                    HttpMethod.Get,
                    GraphUrl + endpoint);

            request.Headers.Authorization =
                new AuthenticationHeaderValue(
                    "Bearer",
                    accessToken);

            using HttpResponseMessage response =
                await Http.SendAsync(request);

            EnsureSuccess(response);

            string json =
                await response.Content.ReadAsStringAsync();

            return JsonDocument.Parse(json);
        }


        // =====================================================
        // GRAPH PATCH
        // =====================================================

        private static async Task PatchAsync(
            object payload,
            string accessToken)
        {
            using HttpRequestMessage request =
                new(
                    HttpMethod.Patch,
                    GraphUrl + "/me/mailboxSettings");

            request.Headers.Authorization =
                new AuthenticationHeaderValue(
                    "Bearer",
                    accessToken);

            request.Content = JsonContent.Create(payload);

            using HttpResponseMessage response =
                await Http.SendAsync(request);

            EnsureSuccess(response);
        }


        private static void EnsureSuccess(
            HttpResponseMessage response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"Microsoft Graph error: " +
                    $"{(int)response.StatusCode} " +
                    $"{response.ReasonPhrase}");
            }
        }
    }
}