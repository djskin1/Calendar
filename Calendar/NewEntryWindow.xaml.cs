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


            // =============================================
            // VALIDATE EMPLOYEE
            // =============================================

            if (EmployeeComboBox.SelectedItem
                is not User selectedUser)
            {
                ShowWarning(
                    "SelectEmployee",
                    "Please select an employee.");

                return;
            }


            // =============================================
            // VALIDATE DATE
            // =============================================

            if (EntryDatePicker.SelectedDate
                is not DateTime selectedDate)
            {
                ShowWarning(
                    "SelectDate",
                    "Please select a date.");

                return;
            }

            selectedDate = selectedDate.Date;


            // =============================================
            // VALIDATE STATUS
            // =============================================

            if (StatusComboBox.SelectedItem
                is not CalendarStatusOption selectedStatusOption)
            {
                ShowWarning(
                    "SelectStatus",
                    "Please select a calendar status.");

                return;
            }


            // =============================================
            // WEEKEND CHECK
            // =============================================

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

            string recurrence = GetSelectedRecurrence();

            string? notes =
                string.IsNullOrWhiteSpace(NotesTextBox.Text)

                    ? null

                    : NotesTextBox.Text.Trim();


            try
            {
                _isSaving = true;

                SaveEntryButton.IsEnabled = false;

                using CentralCalendarDbContext database =
                    new();

                await using var transaction =
                    await database.Database.BeginTransactionAsync(
                        System.Data.IsolationLevel.Serializable);


                // =========================================
                // VERIFY CALENDAR PERMISSIONS
                // =========================================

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


                // =========================================
                // VERIFY CURRENT STATUS
                // =========================================

                CalendarStatus? selectedStatus =
                    await database.CalendarStatuses
                        .AsNoTracking()
                        .FirstOrDefaultAsync(status =>
                            status.Id == selectedStatusId &&
                            status.IsActive &&
                            status.IsSelectable);

                if (selectedStatus == null)
                {
                    ShowWarning(
                        "SelectStatus",
                        "Please select an available calendar status.");

                    return;
                }


                // =========================================
                // BLOCKING PUBLIC HOLIDAY
                // =========================================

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


                // =========================================
                // FIND EXISTING ENTRY
                // =========================================

                CalendarEntry? existing =
                    await database.CalendarEntries
                        .FirstOrDefaultAsync(entry =>
                            entry.UserId == selectedUserId &&
                            entry.Date == selectedDate);


                // =========================================
                // CREATE NEW ENTRY
                // =========================================

                if (existing == null)
                {
                    database.CalendarEntries.Add(
                        new CalendarEntry
                        {
                            UserId = selectedUserId,

                            Date = selectedDate,

                            StatusCode =
                                selectedStatus.Code,

                            Recurrence = recurrence,

                            Notes = notes,

                            CreatedAt = DateTime.UtcNow
                        });
                }


                // =========================================
                // UPDATE EXISTING ENTRY
                // =========================================

                else
                {
                    existing.StatusCode =
                        selectedStatus.Code;

                    existing.Recurrence =
                        recurrence;

                    existing.Notes =
                        notes;

                    existing.ModifiedAt =
                        DateTime.UtcNow;
                }


                // =========================================
                // SAVE DATABASE CHANGES
                // =========================================

                await database.SaveChangesAsync();

                await transaction.CommitAsync();

                _isSaving = false;

                DialogResult = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{GetText("NewEntrySaveError", "Unable to save the calendar entry.")}\n\n" +
                    ex.Message,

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