using Calendar.Data;
using Calendar.Localization;
using Calendar.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Identity.Client;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Interop;

namespace Calendar.Services
{
    public sealed class EntraGraphService
    {
        private static readonly HttpClient HttpClient =
            new();


        private static readonly JsonSerializerOptions
            JsonOptions =
                new()
                {
                    PropertyNameCaseInsensitive =
                        true
                };


        private readonly EntraConfiguration _configuration;
        private readonly IntPtr _parentWindowHandle;


        public EntraGraphService(
            EntraConfiguration configuration,
            IntPtr parentWindowHandle)
        {
            _configuration =
                configuration;

            _parentWindowHandle =
                parentWindowHandle;
        }


        // =================================================
        // CONNECTION TEST
        // =================================================

        public async Task<EntraUserProfile> TestConnectionAsync(
            bool rememberSignIn = false)
        {
            string accessToken =
                await EntraAuthenticationService
                    .GetSignInAccessTokenAsync(
                        _parentWindowHandle,
                        rememberSignIn);

            const string url =
                "https://graph.microsoft.com/v1.0/me" +
                "?$select=id,displayName,userPrincipalName";

            return await GetAsync<EntraUserProfile>(
                url,
                accessToken);
        }

        public async Task<EntraUserProfile?>
            TryWindowsSsoAsync()
        {
            string? accessToken =
                await EntraAuthenticationService
                    .TryGetWindowsSsoAccessTokenAsync(
                        _parentWindowHandle);

            if (string.IsNullOrWhiteSpace(accessToken))
            {
                return null;
            }

            const string url =
                "https://graph.microsoft.com/v1.0/me" +
                "?$select=id,displayName,userPrincipalName";

            return await GetAsync<EntraUserProfile>(
                url,
                accessToken);
        }

        // =====================================================
        // USER SYNCHRONIZATION
        // =====================================================

        public async Task<int> SyncUsersAsync()
        {
            string accessToken =
                await EntraAuthenticationService
                    .GetUserSyncAccessTokenAsync(_parentWindowHandle);

            List<EntraGraphUser> entraUsers =
                await LoadAllUsersAsync(accessToken);

            if (entraUsers.Count == 0)
            {
                throw new InvalidOperationException(
                    "Microsoft Graph returned no users. Synchronization aborted.");
            }

            using CentralCalendarDbContext database = new();

            Role? defaultRole =
                await database.Roles
                    .FirstOrDefaultAsync(role =>
                        role.Code == "user" &&
                        role.IsActive);

            if (defaultRole == null)
            {
                throw new InvalidOperationException(
                    "The default User role does not exist.");
            }

            List<User> databaseUsers =
                await database.Users
                    .Include(user => user.UserRoles)
                    .ToListAsync();

            Dictionary<string, User> usersByObjectId =
                databaseUsers
                    .Where(user =>
                        !string.IsNullOrWhiteSpace(user.EntraObjectId))
                    .ToDictionary(
                        user => user.EntraObjectId!,
                        StringComparer.OrdinalIgnoreCase);

            HashSet<string> receivedObjectIds =
                new(StringComparer.OrdinalIgnoreCase);

            int synchronizedUsers = 0;

            foreach (EntraGraphUser entraUser in entraUsers)
            {
                if (!Guid.TryParse(entraUser.Id, out Guid objectId) ||
                    string.IsNullOrWhiteSpace(entraUser.UserType) ||
                    entraUser.AccountEnabled == null)
                {
                    throw new InvalidOperationException(
                        "Microsoft Graph returned incomplete user information.");
                }

                string entraObjectId = objectId.ToString();

                if (!receivedObjectIds.Add(entraObjectId))
                {
                    continue;
                }

                bool isInternalUser =
                    string.Equals(
                        entraUser.UserType,
                        "Member",
                        StringComparison.OrdinalIgnoreCase);

                bool isAllowed =
                    isInternalUser &&
                    entraUser.AccountEnabled == true;

                usersByObjectId.TryGetValue(
                    entraObjectId,
                    out User? databaseUser);

                // Disabled accounts and guests are not imported.
                // Previously imported accounts are deactivated.

                if (!isAllowed)
                {
                    if (databaseUser != null)
                    {
                        databaseUser.IsActive = false;
                    }

                    continue;
                }

                string displayName =
                    string.IsNullOrWhiteSpace(entraUser.DisplayName)
                        ? entraUser.UserPrincipalName ?? entraObjectId
                        : entraUser.DisplayName;

                string? email =
                    string.IsNullOrWhiteSpace(entraUser.Mail)
                        ? entraUser.UserPrincipalName
                        : entraUser.Mail;


                if (databaseUser == null)
                {
                    databaseUser = new User
                    {
                        EntraObjectId = entraObjectId,
                        DisplayName = displayName,
                        Email = email,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    };

                    // Assign the standard User role to new employees.

                    databaseUser.UserRoles.Add(
                        new UserRole
                        {
                            RoleId = defaultRole.Id
                        });

                    database.Users.Add(databaseUser);
                }
                else
                {
                    // Update existing employees without replacing
                    // their identity, assigned roles or calendar data.

                    databaseUser.DisplayName = displayName;
                    databaseUser.Email = email;

                    // Do not automatically reactivate locally
                    // disabled Central Calendar accounts.
                }

                synchronizedUsers++;
            }


            // Deactivate Entra users no longer returned by Graph.
            // Local users without an EntraObjectId are left untouched.

            foreach (User databaseUser in databaseUsers)
            {
                if (!string.IsNullOrWhiteSpace(databaseUser.EntraObjectId) &&
                    !receivedObjectIds.Contains(databaseUser.EntraObjectId))
                {
                    databaseUser.IsActive = false;
                }
            }

            await database.SaveChangesAsync();

            return synchronizedUsers;
        }

        // =====================================================
        // GRAPH USER PAGINATION
        // =====================================================

        private async Task<List<EntraGraphUser>>
            LoadAllUsersAsync(string accessToken)
        {
            List<EntraGraphUser> result = new();

            string? nextUrl =
                "https://graph.microsoft.com/v1.0/users" +
                "?$select=id,displayName,mail,userPrincipalName," +
                "accountEnabled,userType" +
                "&$top=999";

            HashSet<string> visitedPages =
                new(StringComparer.Ordinal);

            while (!string.IsNullOrWhiteSpace(nextUrl))
            {
                if (!visitedPages.Add(nextUrl))
                {
                    throw new InvalidOperationException(
                        "Microsoft Graph returned a repeated page.");
                }

                EntraGraphCollection<EntraGraphUser> page =
                    await GetAsync<EntraGraphCollection<EntraGraphUser>>(
                        nextUrl,
                        accessToken);

                result.AddRange(page.Value);

                nextUrl = page.NextLink;
            }

            return result;
        }

        // =================================================
        // GROUP SYNC
        // =================================================

        public async Task<int>
            SyncGroupsAsync()
        {
           string accessToken =
                await GetAuthenticationAsync();


            List<EntraGraphGroup> entraGroups =
                await LoadAllGroupsAsync(
                    accessToken);


            DateTime syncTime =
                DateTime.UtcNow;


            using CentralCalendarDbContext database =
                new();


            List<CalendarGroup> databaseGroups =
                await database.calendarGroups
                    .ToListAsync();


            HashSet<string> receivedObjectIds =
                new(
                    StringComparer.OrdinalIgnoreCase);


            foreach (EntraGraphGroup entraGroup
                     in entraGroups)
            {
                if (string.IsNullOrWhiteSpace(
                    entraGroup.Id))
                {
                    continue;
                }


                receivedObjectIds.Add(
                    entraGroup.Id);


                CalendarGroup? databaseGroup =
                    databaseGroups
                        .FirstOrDefault(group =>
                            group.EntraObjectId.Equals(
                                entraGroup.Id,
                                StringComparison.OrdinalIgnoreCase));


                bool isMicrosoft365Group =
                    entraGroup.GroupTypes.Any(
                        type =>
                            type.Equals(
                                "Unified",
                                StringComparison.OrdinalIgnoreCase));


                bool isSecurityGroup =
                    entraGroup.SecurityEnabled ==
                    true;


                if (databaseGroup == null)
                {
                    database.calendarGroups.Add(
                        new CalendarGroup
                        {
                            EntraObjectId =
                                entraGroup.Id,

                            DisplayName =
                                entraGroup.DisplayName ??
                                "",

                            Description =
                                entraGroup.Description,

                            IsSecurityGroup =
                                isSecurityGroup,

                            IsMicrosoft365Group =
                                isMicrosoft365Group,

                            // Nieuwe groep niet automatisch
                            // in kalender tonen.
                            IsVisibleInCalendar =
                                false,

                            IsActive =
                                true,

                            LastSyncedAt =
                                syncTime,

                            CreatedAt =
                                syncTime
                        });
                }
                else
                {
                    databaseGroup.DisplayName =
                        entraGroup.DisplayName ??
                        databaseGroup.DisplayName;

                    databaseGroup.Description =
                        entraGroup.Description;

                    databaseGroup.IsSecurityGroup =
                        isSecurityGroup;

                    databaseGroup.IsMicrosoft365Group =
                        isMicrosoft365Group;

                    databaseGroup.IsActive =
                        true;

                    databaseGroup.LastSyncedAt =
                        syncTime;

                    databaseGroup.ModifiedAt =
                        syncTime;

                    // IsVisibleInCalendar NIET wijzigen.
                    // Dat is een lokale Central Calendar instelling.
                }
            }


            // Groepen die niet meer door Entra worden
            // teruggegeven niet verwijderen.
            // Alleen inactive zetten.
            foreach (CalendarGroup databaseGroup
                     in databaseGroups)
            {
                if (!receivedObjectIds.Contains(
                    databaseGroup.EntraObjectId))
                {
                    databaseGroup.IsActive =
                        false;

                    databaseGroup.ModifiedAt =
                        syncTime;
                }
            }


            EntraConfiguration? configuration =
                await database.entraConfigurations
                    .FirstOrDefaultAsync();


            if (configuration != null)
            {
                configuration.LastGroupSyncAt =
                    syncTime;

                configuration.ModifiedAt =
                    syncTime;
            }


            await database.SaveChangesAsync();
            await SyncVisibleGroupMembersAsync(accessToken);
            return entraGroups.Count;
        }

        // =====================================================
        // VISIBLE GROUP MEMBERS
        // =====================================================

        public async Task<int> SyncVisibleGroupMembersAsync()
        {
            string accessToken =
                await GetAuthenticationAsync();

            return await SyncVisibleGroupMembersAsync(
                accessToken);
        }


        private async Task<int> SyncVisibleGroupMembersAsync(
            string accessToken)
        {
            using CentralCalendarDbContext database = new();

            List<CalendarGroup> groups =
                await database.calendarGroups
                    .AsNoTracking()
                    .Where(group =>
                        group.IsActive &&
                        group.IsVisibleInCalendar)
                    .ToListAsync();

            List<User> users =
                await database.Users
                    .AsNoTracking()
                    .Where(user => user.EntraObjectId != null)
                    .ToListAsync();

            Dictionary<string, int> usersByObjectId =
                users.ToDictionary(
                    user => user.EntraObjectId!,
                    user => user.Id,
                    StringComparer.OrdinalIgnoreCase);

            HashSet<(int GroupId, int UserId)> desiredMemberships =
                new();


            // =====================================================
            // DOWNLOAD GROUP MEMBERS
            // =====================================================

            foreach (CalendarGroup group in groups)
            {
                if (!Guid.TryParse(
                        group.EntraObjectId,
                        out Guid groupObjectId))
                {
                    throw new InvalidOperationException(
                        "Invalid Entra group identity.");
                }

                string? nextUrl =
                    "https://graph.microsoft.com/v1.0/groups/" +
                    $"{groupObjectId:D}/transitiveMembers";

                HashSet<string> visitedPages =
                    new(StringComparer.Ordinal);

                while (!string.IsNullOrWhiteSpace(nextUrl))
                {
                    if (!visitedPages.Add(nextUrl))
                    {
                        throw new InvalidOperationException(
                            "Repeated Microsoft Graph page.");
                    }

                    var page =
                        await GetAsync<
                            EntraGraphCollection<EntraUserProfile>>(
                                nextUrl,
                                accessToken);

                    if (page.Value == null)
                    {
                        throw new InvalidOperationException(
                            "Invalid group membership response.");
                    }

                    foreach (EntraUserProfile member in page.Value)
                    {
                        if (usersByObjectId.TryGetValue(
                                member.Id,
                                out int userId))
                        {
                            desiredMemberships.Add(
                                (group.Id, userId));
                        }
                    }

                    nextUrl = page.NextLink;
                }
            }


            // =====================================================
            // UPDATE DATABASE
            // =====================================================

            List<CalendarGroupMember> existingMemberships =
                await database.CalendarGroupMembers
                    .ToListAsync();

            HashSet<(int GroupId, int UserId)> existingKeys =
                existingMemberships
                    .Select(item =>
                        (item.CalendarGroupId, item.UserId))
                    .ToHashSet();

            HashSet<int> selectedGroupIds =
                groups.Select(group => group.Id)
                    .ToHashSet();


            // Remove memberships no longer present in Entra.

            foreach (CalendarGroupMember existing
                     in existingMemberships)
            {
                if (selectedGroupIds.Contains(
                        existing.CalendarGroupId) &&
                    !desiredMemberships.Contains(
                        (existing.CalendarGroupId, existing.UserId)))
                {
                    database.CalendarGroupMembers.Remove(existing);
                }
            }


            // Add missing memberships.

            foreach (var membership in desiredMemberships)
            {
                if (existingKeys.Contains(membership))
                {
                    continue;
                }

                database.CalendarGroupMembers.Add(
                    new CalendarGroupMember
                    {
                        CalendarGroupId = membership.GroupId,
                        UserId = membership.UserId
                    });
            }

            await database.SaveChangesAsync();

            return desiredMemberships.Count;
        }


        // =================================================
        // GRAPH GROUP PAGINATION
        // =================================================

        private async Task<List<EntraGraphGroup>>
            LoadAllGroupsAsync(
                string accessToken)
        {
            List<EntraGraphGroup> result =
                new();


            string? nextUrl =
                "https://graph.microsoft.com/v1.0/groups" +
                "?$select=id,displayName,description," +
                "securityEnabled,groupTypes" +
                "&$top=999";


            while (!string.IsNullOrWhiteSpace(
                nextUrl))
            {
                EntraGraphCollection<EntraGraphGroup>
                    page =
                        await GetAsync<
                            EntraGraphCollection<
                                EntraGraphGroup>>(
                            nextUrl,
                            accessToken);


                if (page.Value != null)
                {
                    result.AddRange(
                        page.Value);
                }


                nextUrl =
                    page.NextLink;
            }


            return result;
        }


        // =================================================
        // AUTHENTICATION
        // =================================================

        private async Task<string>
            GetAuthenticationAsync()
        {
            return await EntraAuthenticationService.GetGraphAccessTokenAsync(
                    _parentWindowHandle);
        }


        // =================================================
        // GRAPH GET
        // =================================================

        private static async Task<T>
            GetAsync<T>(
                string url,
                string accessToken)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? graphUri) ||
    graphUri.Scheme != Uri.UriSchemeHttps ||
    !string.Equals(
        graphUri.Host,
        "graph.microsoft.com",
        StringComparison.OrdinalIgnoreCase) ||
    !string.IsNullOrEmpty(graphUri.UserInfo) ||
    !graphUri.IsDefaultPort)
            {
                throw new InvalidOperationException(
                    "Invalid Microsoft Graph endpoint.");
            }

            using HttpRequestMessage request =
                new(
                    HttpMethod.Get,
                    url);


            request.Headers.Authorization =
                new AuthenticationHeaderValue(
                    "Bearer",
                    accessToken);


            using HttpResponseMessage response =
                await HttpClient.SendAsync(
                    request);


            string json =
                await response.Content
                    .ReadAsStringAsync();


            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    json);
            }


            T? result =
                JsonSerializer.Deserialize<T>(
                    json,
                    JsonOptions);


            if (result == null)
            {
                throw new InvalidOperationException(
                    LocalizationService.Get(
                        "EntraInvalidGraphResponse"));
            }


            return result;
        }
    }


    // =====================================================
    // GRAPH MODELS
    // =====================================================

    public sealed class EntraUserProfile
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = "";


        [JsonPropertyName("displayName")]
        public string DisplayName { get; set; } = "";


        [JsonPropertyName("userPrincipalName")]
        public string UserPrincipalName { get; set; } = "";
    }

    public sealed class EntraGraphUser
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("displayName")]
        public string? DisplayName { get; set; }

        [JsonPropertyName("mail")]
        public string? Mail { get; set; }

        [JsonPropertyName("userPrincipalName")]
        public string? UserPrincipalName { get; set; }

        [JsonPropertyName("accountEnabled")]
        public bool? AccountEnabled { get; set; }

        [JsonPropertyName("userType")]
        public string? UserType { get; set; }
    }

    public sealed class EntraGraphGroup
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = "";


        [JsonPropertyName("displayName")]
        public string? DisplayName { get; set; }


        [JsonPropertyName("description")]
        public string? Description { get; set; }


        [JsonPropertyName("securityEnabled")]
        public bool? SecurityEnabled { get; set; }


        [JsonPropertyName("groupTypes")]
        public List<string> GroupTypes { get; set; } =
            new();
    }


    public sealed class EntraGraphCollection<T>
    {
        [JsonPropertyName("value")]
        public List<T> Value { get; set; } =
            new();


        [JsonPropertyName("@odata.nextLink")]
        public string? NextLink { get; set; }
    }
}