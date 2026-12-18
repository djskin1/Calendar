using Calendar.Data;
using Calendar.Models;
using Calendar.Localization;
using Microsoft.EntityFrameworkCore;

namespace Calendar.Services
{
    public static class CalendarDelegationService
    {
        // =====================================================
        // EDITABLE CALENDARS
        // =====================================================

        private static IQueryable<User> EditableUsersQuery(
            CentralCalendarDbContext database,
            int editorUserId)
        {
            return database.Users
                .AsNoTracking()
                .Where(user =>
                    user.IsActive &&

                    database.Users.Any(editor =>
                        editor.Id == editorUserId &&
                        editor.IsActive &&
                        editor.EntraObjectId != null &&

                        editor.UserRoles.Any(userRole =>
                            userRole.Role != null &&
                            userRole.Role.IsActive &&

                            userRole.Role.RolePermissions.Any(
                                rolePermission =>
                                    rolePermission.Permission != null &&
                                    (
                                        rolePermission.Permission.Code ==
                                            "calendar.edit.own" ||

                                        rolePermission.Permission.Code ==
                                            "calendar.edit.all"
                                    )))) &&

                    (
                        user.Id == editorUserId ||

                        database.CalendarDelegations.Any(
                            delegation =>
                                delegation.OwnerUserId == user.Id &&
                                delegation.DelegateUserId == editorUserId)
                    ));
        }


        // =====================================================
        // EMPLOYEE SELECTION
        // =====================================================

        public static async Task<List<User>> GetEditableUsersAsync(
            int editorUserId)
        {
            using CentralCalendarDbContext database = new();

            return await EditableUsersQuery(
                    database,
                    editorUserId)
                .OrderByDescending(user =>
                    user.Id == editorUserId)
                .ThenBy(user => user.DisplayName)
                .ToListAsync();
        }


        // =====================================================
        // VERIFY EDIT PERMISSIONS
        // =====================================================

        public static async Task<bool> CanEditCalendarAsync(
            CentralCalendarDbContext database,
            int editorUserId,
            int ownerUserId)
        {
            return await EditableUsersQuery(
                    database,
                    editorUserId)
                .AnyAsync(user =>
                    user.Id == ownerUserId);
        }


        // =====================================================
        // VERIFY ACTIVE EMPLOYEE
        // =====================================================

        private static async Task EnsureActiveEmployeeAsync(
            CentralCalendarDbContext database,
            int userId)
        {
            bool isActiveEmployee =
                await database.Users.AnyAsync(user =>
                    user.Id == userId &&
                    user.IsActive &&
                    user.EntraObjectId != null);

            if (!isActiveEmployee)
            {
                throw new UnauthorizedAccessException(
                    LocalizationService.Get(
                        "CalendarEntryAccessDenied"));
            }
        }


        // =====================================================
        // LOAD PERSONAL DELEGATIONS
        // =====================================================

        public static async Task<(
            List<User> AvailableUsers,
            List<User> DelegatedUsers)>
            GetDelegationSettingsAsync(int ownerUserId)
        {
            using CentralCalendarDbContext database = new();

            await EnsureActiveEmployeeAsync(
                database,
                ownerUserId);

            List<int> delegateIds =
                await database.CalendarDelegations
                    .Where(item =>
                        item.OwnerUserId == ownerUserId)
                    .Select(item => item.DelegateUserId)
                    .ToListAsync();

            List<User> availableUsers =
                await database.Users
                    .AsNoTracking()
                    .Where(user =>
                        user.Id != ownerUserId &&
                        user.IsActive &&
                        user.EntraObjectId != null &&
                        !delegateIds.Contains(user.Id))
                    .OrderBy(user => user.DisplayName)
                    .ToListAsync();

            List<User> delegatedUsers =
                await database.Users
                    .AsNoTracking()
                    .Where(user =>
                        delegateIds.Contains(user.Id))
                    .OrderBy(user => user.DisplayName)
                    .ToListAsync();

            return (availableUsers, delegatedUsers);
        }


        // =====================================================
        // GRANT OR REVOKE ACCESS
        // =====================================================

        public static async Task SetDelegationAsync(
            int ownerUserId,
            int delegateUserId,
            bool grantAccess)
        {
            if (ownerUserId == delegateUserId)
            {
                return;
            }

            using CentralCalendarDbContext database = new();

            await EnsureActiveEmployeeAsync(
                database,
                ownerUserId);

            if (grantAccess)
            {
                await EnsureActiveEmployeeAsync(
                    database,
                    delegateUserId);
            }

            CalendarDelegation? existing =
                await database.CalendarDelegations
                    .SingleOrDefaultAsync(item =>
                        item.OwnerUserId == ownerUserId &&
                        item.DelegateUserId == delegateUserId);

            if (grantAccess && existing == null)
            {
                database.CalendarDelegations.Add(
                    new CalendarDelegation
                    {
                        OwnerUserId = ownerUserId,
                        DelegateUserId = delegateUserId,
                        CreatedAt = DateTime.UtcNow
                    });
            }
            else if (!grantAccess && existing != null)
            {
                database.CalendarDelegations.Remove(existing);
            }

            await database.SaveChangesAsync();
        }
    }
}