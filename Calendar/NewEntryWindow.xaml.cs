using Calendar.Data;
using Calendar.Localization;
using Calendar.Models;
using Calendar.Services;
using Calendar.ViewModels;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Globalization;
using System.Windows.Interop;

namespace CompanyCalendar
{
    public partial class NewEntryWindow : Window
    {
        private readonly int _currentUserId;

        private bool _isSaving;


        // =====================================================
        // CONSTRUCTOR
        // =====================================================

        public NewEntryWindow(int currentUserId)
        {
            _currentUserId = currentUserId;

            InitializeComponent();

            EntryDatePicker.SelectedDate = DateTime.Today;

            RecurrenceComboBox.SelectedIndex = 0;

            Loaded += NewEntryWindow_Loaded;
        }


        // =====================================================
        // LOAD WINDOW
        // =====================================================

        private async void NewEntryWindow_Loaded(
            object sender,
            RoutedEventArgs e)
        {
            Loaded -= NewEntryWindow_Loaded;

            try
            {
                SaveEntryButton.IsEnabled = false;


                // =============================================
                // EMPLOYEES
                // =============================================

                List<User> employees =
                    await CalendarDelegationService
                        .GetEditableUsersAsync(_currentUserId);

                employees = employees
                    .OrderByDescending(user =>
                        user.Id == _currentUserId)
                    .ThenBy(user => user.DisplayName)
                    .ToList();

                User? currentUser =
                    employees.FirstOrDefault(user =>
                        user.Id == _currentUserId);

                if (currentUser == null)
                {
                    ShowWarning(
                        "CalendarEntryAccessDenied",
                        "You do not have permission to edit this calendar.");

                    DialogResult = false;

                    return;
                }

                EmployeeComboBox.ItemsSource =
                    employees;


                // Own account always selected.

                EmployeeComboBox.SelectedValue =
                    _currentUserId;


                // Enable selection only when other
                // delegated calendars are available.

                EmployeeComboBox.IsEnabled =
                    employees.Count > 1;


                // =============================================
                // CALENDAR STATUSES
                // =============================================

                using CentralCalendarDbContext database =
                    new();

                List<CalendarStatus> statuses =
                    await database.CalendarStatuses
                        .AsNoTracking()
                        .Where(status =>
                            status.IsActive &&
                            status.IsSelectable)
                        .OrderBy(status =>
                            status.SortOrder)
                        .ToListAsync();

                List<CalendarStatusOption> statusOptions =
                    statuses
                        .Select(status =>
                            new CalendarStatusOption
                            {
                                Id = status.Id,

                                Code = status.Code,

                                DisplayName =
                                    GetLocalizedStatusName(status),

                                Status = status
                            })
                        .ToList();

                StatusComboBox.ItemsSource =
                    statusOptions;

                if (statusOptions.Count > 0)
                {
                    StatusComboBox.SelectedIndex = 0;

                    SaveEntryButton.IsEnabled = true;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{GetText("NewEntryLoadError", "Unable to load the calendar entry window.")}\n\n" +
                    ex.Message,

                    LocalizationService.Get("AppName"),

                    MessageBoxButton.OK,

                    MessageBoxImage.Error);

                DialogResult = false;
            }
        }


        // =====================================================
        // LOCALIZED STATUS NAME
        // =====================================================

        private static string GetLocalizedStatusName(
            CalendarStatus status)
        {
            if (string.IsNullOrWhiteSpace(
                    status.DisplayNameResourceKey))
            {
                return status.DisplayName;
            }

            return GetText(
                status.DisplayNameResourceKey,
                status.DisplayName);
        }

        // =====================================================
        // OUT OF OFFICE TIME VISIBILITY
        // =====================================================

        private void StatusComboBox_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e)
        {
            if (OutOfOfficeTimePanel == null ||
                OooStartTimeLabel == null ||
                OooStartTimeTextBox == null ||
                OooEndTimeTextBox == null)
            {
                return;
            }

            if (StatusComboBox.SelectedItem
                is not CalendarStatusOption option)
            {
                OutOfOfficeTimePanel.Visibility =
                    Visibility.Collapsed;

                return;
            }

            bool requiresOoo =
                OutOfOfficeService
                    .RequiresOutOfOffice(option.Code);

            OutOfOfficeTimePanel.Visibility =
                requiresOoo
                    ? Visibility.Visible
                    : Visibility.Collapsed;

            if (!requiresOoo)
            {
                return;
            }

            bool departureTime =
                OutOfOfficeService
                    .RequiresDepartureTime(option.Code);

            OooStartTimeLabel.SetResourceReference(
                TextBlock.TextProperty,
                departureTime
                    ? "OooDepartureTime"
                    : "OooStartTime");

            OooStartTimeTextBox.Text =
                departureTime ? "" : "00:00";

            OooEndTimeTextBox.Text = "24:00";
        }


        // =====================================================
        // VALIDATE OUT OF OFFICE TIMES
        // =====================================================

        private bool TryGetOutOfOfficePeriod(
            DateTime selectedDate,
            out DateTime startUtc,
            out DateTime endUtc)
        {
            startUtc = default;
            endUtc = default;

            if (!TimeSpan.TryParseExact(
                    OooStartTimeTextBox.Text.Trim(),
                    @"hh\:mm",
                    CultureInfo.InvariantCulture,
                    out TimeSpan start))
            {
                return false;
            }

            TimeSpan end;

            if (OooEndTimeTextBox.Text.Trim() == "24:00")
            {
                end = TimeSpan.FromDays(1);
            }
            else if (!TimeSpan.TryParseExact(
                         OooEndTimeTextBox.Text.Trim(),
                         @"hh\:mm",
                         CultureInfo.InvariantCulture,
                         out end))
            {
                return false;
            }

            if (end <= start)
            {
                return false;
            }

            DateTime localStart =
                DateTime.SpecifyKind(
                    selectedDate.Date.Add(start),
                    DateTimeKind.Unspecified);

            DateTime localEnd =
                DateTime.SpecifyKind(
                    selectedDate.Date.Add(end),
                    DateTimeKind.Unspecified);

            TimeZoneInfo zone = TimeZoneInfo.Local;

            if (zone.IsInvalidTime(localStart) ||
                zone.IsInvalidTime(localEnd) ||
                zone.IsAmbiguousTime(localStart) ||
                zone.IsAmbiguousTime(localEnd))
            {
                return false;
            }

            startUtc =
                TimeZoneInfo.ConvertTimeToUtc(
                    localStart, zone);

            endUtc =
                TimeZoneInfo.ConvertTimeToUtc(
                    localEnd, zone);

            return true;
        }

        // =====================================================
        // RECURRENCE
        // =====================================================

        private string GetSelectedRecurrence()
        {
            if (RecurrenceComboBox.SelectedItem
                is not ComboBoxItem item)
            {
                return "Once";
            }

            return item.Tag?.ToString() switch
            {
                "Daily" => "Daily",

                "Weekly" => "Weekly",

                "Every2Weeks" => "Every2Weeks",

                "Every3Weeks" => "Every3Weeks",

                "Every4Weeks" => "Every4Weeks",

                _ => "Once"
            };
        }


        // =====================================================
        // CANCEL
        // =====================================================

        private void CancelButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_isSaving)
            {
                return;
            }

            DialogResult = false;
        }

        protected override void OnClosing(
            CancelEventArgs e)
        {
            base.OnClosing(e);

            if (_isSaving)
            {
                e.Cancel = true;
            }
        }


        // =====================================================
        // SAVE CALENDAR ENTRY
        // =====================================================

        private async void SaveButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            if (_isSaving)
            {
                return;
            }

            if (EmployeeComboBox.SelectedItem
                is not User selectedUser)
            {
                ShowWarning(
                    "SelectEmployee",
                    "Please select an employee.");

                return;
            }

            if (EntryDatePicker.SelectedDate
                is not DateTime selectedDate)
            {
                ShowWarning(
                    "SelectDate",
                    "Please select a date.");

                return;
            }

            selectedDate = selectedDate.Date;

            if (StatusComboBox.SelectedItem
                is not CalendarStatusOption selectedStatusOption)
            {
                ShowWarning(
                    "SelectStatus",
                    "Please select a calendar status.");

                return;
            }

            if (selectedDate.DayOfWeek == DayOfWeek.Saturday ||
                selectedDate.DayOfWeek == DayOfWeek.Sunday)
            {
                ShowWarning(
                    "CannotCreateOnWeekend",
                    "Calendar entries cannot be created on weekends.");

                return;
            }

            int selectedUserId = selectedUser.Id;

            int selectedStatusId = selectedStatusOption.Id;

            string statusCode = selectedStatusOption.Code;

            string recurrence = GetSelectedRecurrence();

            string? notes =
                string.IsNullOrWhiteSpace(NotesTextBox.Text)
                    ? null
                    : NotesTextBox.Text.Trim();

            bool requiresOutOfOffice =
                OutOfOfficeService
                    .RequiresOutOfOffice(statusCode);

            bool requiresMailboxUpdate =
                requiresOutOfOffice || statusCode == "OFFI";

            DateTime? oooStartUtc = null;
            DateTime? oooEndUtc = null;


            // =====================================================
            // VALIDATE OUT OF OFFICE PERIOD
            // =====================================================

            if (requiresOutOfOffice)
            {
                if (!TryGetOutOfOfficePeriod(
                        selectedDate,
                        out DateTime startUtc,
                        out DateTime endUtc))
                {
                    ShowWarning(
                        "OooInvalidTime",
                        "Enter a valid start and end time (HH:mm).");

                    return;
                }

                oooStartUtc = startUtc;
                oooEndUtc = endUtc;

                if (string.IsNullOrWhiteSpace(notes))
                {
                    notes = GetText(
                        "DefaultOutOfOfficeMessage",
                        "Thank you for your message.\n\n" +
                        "I am currently out of the office " +
                        "and will respond upon my return.\n\n" +
                        "Kind regards");
                }
            }


            // =====================================================
            // SAVE CENTRAL CALENDAR ENTRY
            // =====================================================

            _isSaving = true;
            SaveEntryButton.IsEnabled = false;

            try
            {
                using (CentralCalendarDbContext database = new())
                {
                    await using var transaction =
                        await database.Database.BeginTransactionAsync(
                            System.Data.IsolationLevel.Serializable);

                    bool canEdit =
                        await CalendarDelegationService
                            .CanEditCalendarAsync(
                                database,
                                _currentUserId,
                                selectedUserId);

                    if (!canEdit)
                    {
                        ShowWarning(
                            "CalendarEntryAccessDenied",
                            "You do not have permission to edit this calendar.");

                        return;
                    }

                    CalendarStatus? selectedStatus =
                        await database.CalendarStatuses
                            .AsNoTracking()
                            .FirstOrDefaultAsync(status =>
                                status.Id == selectedStatusId &&
                                status.Code == statusCode &&
                                status.IsActive &&
                                status.IsSelectable);

                    if (selectedStatus == null)
                    {
                        ShowWarning(
                            "SelectStatus",
                            "Please select an available calendar status.");

                        return;
                    }

                    bool isPublicHoliday =
                        await database.PublicHolidays
                            .AnyAsync(holiday =>
                                holiday.IsActive &&
                                holiday.IsOfficialPublicHoliday &&
                                holiday.Date == selectedDate &&

                                database.PublicHolidayCountries.Any(
                                    country =>
                                        country.IsSelected &&
                                        country.IsBlockingCountry &&
                                        country.CountryCode ==
                                            holiday.CountryCode));

                    if (isPublicHoliday)
                    {
                        ShowWarning(
                            "CannotCreateOnHoliday",
                            "Calendar entries cannot be created on this public holiday.");

                        return;
                    }

                    CalendarEntry? existing =
                        await database.CalendarEntries
                            .FirstOrDefaultAsync(entry =>
                                entry.UserId == selectedUserId &&
                                entry.Date == selectedDate);

                    if (existing == null)
                    {
                        database.CalendarEntries.Add(
                            new CalendarEntry
                            {
                                UserId = selectedUserId,

                                Date = selectedDate,

                                StatusCode = statusCode,

                                Recurrence = recurrence,

                                Notes = notes,

                                OutOfOfficeStartUtc = oooStartUtc,

                                OutOfOfficeEndUtc = oooEndUtc,

                                CreatedAt = DateTime.UtcNow
                            });
                    }
                    else
                    {
                        existing.StatusCode = statusCode;

                        existing.Recurrence = recurrence;

                        existing.Notes = notes;

                        existing.OutOfOfficeStartUtc = oooStartUtc;

                        existing.OutOfOfficeEndUtc = oooEndUtc;

                        existing.ModifiedAt = DateTime.UtcNow;
                    }

                    await database.SaveChangesAsync();

                    await transaction.CommitAsync();
                }


                // =============================================
                // SYNCHRONIZE MICROSOFT 365
                // =============================================

                if (requiresMailboxUpdate)
                {
                    if (selectedUserId != _currentUserId)
                    {
                        ShowWarning(
                            "OooDelegatedMailbox",
                            "Calendar entry saved. Outlook synchronization " +
                            "for delegated employees requires the central service.");
                    }
                    else
                    {
                        try
                        {
                            IntPtr windowHandle =
                                new WindowInteropHelper(this).Handle;

                            string result =
                                await OutOfOfficeService.ApplyAsync(
                                    windowHandle,
                                    selectedUser.EntraObjectId ?? "",
                                    statusCode,
                                    selectedDate,
                                    oooStartUtc,
                                    oooEndUtc,
                                    notes,
                                    () =>
                                        MessageBox.Show(
                                            GetText(
                                                "OooConfirmReplacement",
                                                "An Out of Office configuration " +
                                                "already exists. Replace or disable it?"),

                                            "Microsoft 365 – Out of Office",

                                            MessageBoxButton.YesNo,

                                            MessageBoxImage.Question,

                                            MessageBoxResult.No)

                                        == MessageBoxResult.Yes);

                            string? message = result switch
                            {
                                "Scheduled" => GetText(
                                    "OooScheduled",
                                    "Out of Office has been scheduled in Microsoft 365."),

                                "Disabled" => GetText(
                                    "OooDisabled",
                                    "Out of Office has been disabled in Microsoft 365."),

                                "Cancelled" => GetText(
                                    "OooCancelled",
                                    "Calendar entry saved. Outlook settings were not changed."),

                                "OfficeNotToday" => GetText(
                                    "OooOfficeNotToday",
                                    "Calendar entry saved. Outlook was not changed " +
                                    "because the Office entry is not for today."),

                                "PeriodExpired" => GetText(
                                    "OooPeriodExpired",
                                    "Calendar entry saved. The Out of Office period has expired."),

                                _ => null
                            };

                            if (message != null)
                            {
                                MessageBox.Show(
                                    message,
                                    "Microsoft 365 – Out of Office",
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Information);
                            }
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(
                                GetText(
                                    "OooSyncError",
                                    "The calendar entry was saved, but the " +
                                    "Outlook update could not be confirmed.") +

                                "\n\n" + ex.Message,

                                "Microsoft 365 – Out of Office",

                                MessageBoxButton.OK,

                                MessageBoxImage.Warning);
                        }
                    }
                }

                _isSaving = false;

                DialogResult = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    GetText(
                        "NewEntrySaveError",
                        "Unable to save the calendar entry.") +

                    "\n\n" + ex.Message,

                    LocalizationService.Get("AppName"),

                    MessageBoxButton.OK,

                    MessageBoxImage.Error);
            }
            finally
            {
                _isSaving = false;

                SaveEntryButton.IsEnabled = true;
            }
        }

        // =====================================================
        // LOCALIZATION FALLBACK
        // =====================================================

        private static string GetText(
            string resourceKey,
            string fallback)
        {
            string value =
                LocalizationService.Get(resourceKey);

            return string.IsNullOrWhiteSpace(value) ||
                   value == resourceKey

                ? fallback

                : value;
        }


        // =====================================================
        // WARNING MESSAGE
        // =====================================================

        private void ShowWarning(
            string resourceKey,
            string fallback)
        {
            MessageBox.Show(
                GetText(resourceKey, fallback),

                LocalizationService.Get("AppName"),

                MessageBoxButton.OK,

                MessageBoxImage.Warning);
        }
    }
}