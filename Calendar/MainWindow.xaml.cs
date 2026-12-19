using Calendar;
using Calendar.Data;
using Calendar.Localization;
using Calendar.Models;
using Calendar.ViewModels;
using Calendar.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using SharpVectors.Converters;
using SharpVectors.Renderers.Wpf;
using System;
using System.IO;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Input;
using System.Windows.Interop;
using System.Linq.Expressions;

namespace CompanyCalendar
{
    public partial class MainWindow : Window
    {
        private bool _isAuthenticated = false;
        private bool _isLocalAdministrator = false;
        private bool _isEntraGlobalAdministrator = false;
        private bool _isEntraAppAdministrator = false;
        private int? _currentEntraUserId;
        private int? _currentLocalAdministratorId;
        private bool _isApplyingPersonalSettings;
        private bool _isSavingPersonalSettings;
        private bool _accountActionInProgress = false;
        private byte[]? _brandingLogoData;
        private string? _brandingLogoFileName;
        private string? _brandingLogoContentType;
        private string? _currentUserName;
        private string? _selectedBackupFile;
        private DateTime _startDate;
        private bool _updatingDatePicker;
        private bool _automaticSsoAttempted;

        private const int DaysVisible = 17;
        private const int CalendarDaysToShow = 14;

        private int? _selectedCompanyEventId;
        private bool _isCreatingCompanyEvent;

        private static readonly Version CurrentClientVersion = new(2, 0, 0);

        private readonly ObservableCollection<EmployeeCalendarRow> _employees = new();

        private readonly ObservableCollection<SearchResultItem>
            _searchResults = new();

        private bool HasAdminAccess =>
            _isAuthenticated &&
            (_isLocalAdministrator ||
            _isEntraGlobalAdministrator ||
            _isEntraAppAdministrator);

        private readonly DispatcherTimer _searchTimer =
            new DispatcherTimer();

        private readonly System.Threading.SemaphoreSlim
            _calendarLoadGate = new(1, 1);

        private bool IsLocalAdministrator()
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();

            SecurityIdentifier administratorsSid =
                new SecurityIdentifier(
                    WellKnownSidType.BuiltinAdministratorsSid,
                    null);

            return identity.Groups?
                .Any(group => group.Equals(administratorsSid))
                ?? false;
        }

        private void UpdateAccountAccess()
        {
            UpdateAdminAccess();
        }

        private async Task TestDatabaseConnectionAsync()
        {
            try
            {
                using CentralCalendarDbContext database =
                    new CentralCalendarDbContext();

                bool canConnect =
                    await database.Database.CanConnectAsync();

                if (canConnect)
                {
                    MessageBox.Show(
                        LocalizationService.Get("Connected"),
                        "Calendar",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show(
                        LocalizationService.Get("NotConnected"),
                        "Calendar",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("DBError1"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }

            VersionButton.Content =
                $"Version {VersionService.CurrentVersion}";
        }

        private async Task LoadBrandingEditorAsync()
        {
            try
            {
                ApplicationBranding branding =
                    await BrandingService.GetAsync();

                BrandingCompanyNameTextBox.Text =
                    branding.CompanyName;

                BrandingPrimaryColorTextBox.Text =
                    branding.PrimaryColor;

                BrandingAccentColorTextBox.Text =
                    branding.AccentColor;

                _brandingLogoData =
                    branding.LogoData;

                _brandingLogoFileName =
                    branding.LogoFileName;

                _brandingLogoContentType =
                    branding.LogoContentType;

                BrandingLogoFileNameText.Text =
                    _brandingLogoFileName ?? "Default Logo";

                if (branding.LogoData != null &&
                    branding.LogoData.Length > 0)
                {
                    BrandingLogoPreview.Source =
                        CreateLogoImageSource(
                            branding.LogoData,
                            branding.LogoContentType);
                }
                else
                {
                    BrandingLogoPreview.Source =
                        CreateDefaultLogoImageSource();
                }

                UpdateBrandingColorPreviews();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("BrandingLoadError"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private async Task LoadUsersAndAdministratorsAsync()
        {
            try
            {
                AdminUsersDataGrid.ItemsSource =
                    await RoleService.GetUsersAsync();

                LocalAdministratorsDataGrid.ItemsSource =
                    await RoleService.GetLocalAdministratorsAsync();


                List<Role> roles =
                    await RoleService.GetRolesAsync();


                RolesListBox.ItemsSource = roles;

                UserRoleComboBox.ItemsSource = roles;
                AdministratorRoleComboBox.ItemsSource = roles;


                if (roles.Count > 0)
                {
                    RolesListBox.SelectedIndex = 0;

                    UserRoleComboBox.SelectedIndex = 0;
                    AdministratorRoleComboBox.SelectedIndex = 0;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{LocalizationService.Get("UsersLoadError")}\n\n{ex.Message}",
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private async void RolesListBox_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e)
        {
            if (RolesListBox.SelectedItem is not Role role)
            {
                return;
            }

            SelectedRoleNameText.Text =
                role.Name;
            List<Permission> permissions =
                await RoleService.GetPermissionsAsync();
            HashSet<int> selectedPermissionIds =
                await RoleService.GetRolePermissionIdsAsync(
                    role.Id);
            RolePermissionsPanel.Children.Clear();

            foreach (Permission permission in permissions)
            {
                CheckBox checkBox =
                    new()
                    {
                        Content =
                            LocalizationService.Get(
                                permission.NameResourceKey),
                        Tag = permission.Id,
                        IsChecked =
                            selectedPermissionIds.Contains(
                                permission.Id),
                        Margin =
                            new Thickness(0, 4, 0, 4),
                        IsEnabled =
                            !role.IsSystemRole
                    };

                RolePermissionsPanel.Children.Add(checkBox);
            }

            SaveRolePermissionsButton.IsEnabled =
                !role.IsSystemRole;
        }

        private async void AddRoleButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            string name =
                NewRoleNameTextBox.Text.Trim();

            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(
                    LocalizationService.Get(
                        "RoleNameRequired"),
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            try
            {
                Role newRole =
                    await RoleService.CreateRoleAsync(
                        name,
                        null);

                NewRoleNameTextBox.Clear();

                await LoadUsersAndAdministratorsAsync();

                RolesListBox.SelectedItem =
                    ((IEnumerable<Role>)RolesListBox.ItemsSource)
                        .FirstOrDefault(
                            role => role.Id == newRole.Id);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private async void SaveRolePermissionsButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            if (RolesListBox.SelectedItem
                is not Role role)
            {
                return;
            }


            List<int> selectedPermissionIds =
                RolePermissionsPanel.Children
                    .OfType<CheckBox>()
                    .Where(checkBox =>
                        checkBox.IsChecked == true)
                    .Select(checkBox =>
                        (int)checkBox.Tag)
                    .ToList();


            try
            {
                await RoleService.SaveRolePermissionsAsync(
                    role.Id,
                    selectedPermissionIds);


                MessageBox.Show(
                    LocalizationService.Get(
                        "PermissionsSaved"),

                    LocalizationService.Get("AppName"),

                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private async void SaveUserSettingsButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            if (!HasAdminAccess)
            {
                return;
            }

            try
            {
                AdminUsersDataGrid.CommitEdit(
                    DataGridEditingUnit.Cell, true);

                AdminUsersDataGrid.CommitEdit(
                    DataGridEditingUnit.Row, true);
                if (AdminUsersDataGrid.ItemsSource
                    is not IEnumerable<AdminUserRow> users)
                {
                    return;
                }

                await RoleService.SaveUserSettingsAsync(users);

                await LoadUsersAndAdministratorsAsync();

                await LoadCalendarFromDatabaseAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private async void AssignUserRoleButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            if (AdminUsersDataGrid.SelectedItem
                is not AdminUserRow user)
            {
                MessageBox.Show(
                    LocalizationService.Get(
                        "SelectUserFirst"),

                    LocalizationService.Get("AppName"),

                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            if (UserRoleComboBox.SelectedItem
                is not Role role)
            {
                return;
            }


            await RoleService.AssignRoleToUserAsync(
                user.Id,
                role.Id);


            await LoadUsersAndAdministratorsAsync();
        }

        private void AdminUsersSectionButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            ShowUsersAdminSection("Users");
        }


        private void AdminAdministratorsSectionButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            ShowUsersAdminSection("Administrators");
        }


        private void AdminRolesSectionButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            ShowUsersAdminSection("Roles");
        }


        private void ShowUsersAdminSection(string section)
        {
            AdminUsersSection.Visibility =
                Visibility.Collapsed;

            AdminAdministratorsSection.Visibility =
                Visibility.Collapsed;

            AdminRolesSection.Visibility =
                Visibility.Collapsed;


            switch (section)
            {
                case "Users":
                    AdminUsersSection.Visibility =
                        Visibility.Visible;
                    break;

                case "Administrators":
                    AdminAdministratorsSection.Visibility =
                        Visibility.Visible;
                    break;

                case "Roles":
                    AdminRolesSection.Visibility =
                        Visibility.Visible;
                    break;
            }
        }

        private async void AssignAdministratorRoleButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            if (LocalAdministratorsDataGrid.SelectedItem
                is not AdminLocalAdministratorRow administrator)
            {
                MessageBox.Show(
                    LocalizationService.Get(
                        "SelectAdministratorFirst"),

                    LocalizationService.Get("AppName"),

                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            if (AdministratorRoleComboBox.SelectedItem
                is not Role role)
            {
                return;
            }


            await RoleService.AssignRoleToAdministratorAsync(
                administrator.Id,
                role.Id);


            await LoadUsersAndAdministratorsAsync();
        }

        private bool _ownOooSyncRunning;

        private DateTime? _lastOwnOooAttemptUtc;


        // =====================================================
        // SYNCHRONIZE SIGNED-IN USER
        // =====================================================

        private async Task<bool> SyncSignedInUserOooAsync(
            bool force = false,
            bool allowInteractive = false)
        {
            if (!_isAuthenticated ||
                !_currentEntraUserId.HasValue ||
                _ownOooSyncRunning)
            {
                return false;
            }

            _ownOooSyncRunning = true;

            try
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
                    return false;
                }

                int interval = Math.Clamp(
                    configuration.OooSyncIntervalMinutes,
                    1,
                    15);

                if (!force &&
                    _lastOwnOooAttemptUtc.HasValue &&
                    _lastOwnOooAttemptUtc.Value
                        .AddMinutes(interval) > DateTime.UtcNow)
                {
                    return false;
                }

                _lastOwnOooAttemptUtc = DateTime.UtcNow;

                await OutOfOfficeSyncService.SyncCurrentUserAsync(
                    _currentEntraUserId.Value,
                    new WindowInteropHelper(this).Handle,
                    allowInteractive);

                return true;
            }
            finally
            {
                _ownOooSyncRunning = false;
            }
        }

        // =====================================================
        // AUTOMATIC OUT OF OFFICE SYNCHRONIZATION
        // =====================================================

        private void StartOooSynchronizationTimer()
        {
            DispatcherTimer syncTimer = new()
            {
                Interval = TimeSpan.FromSeconds(15)
            };

            bool synchronizationRunning = false;

            syncTimer.Tick += async (_, _) =>
            {
                if (synchronizationRunning ||
                    _accountActionInProgress)
                {
                    return;
                }

                try
                {
                    synchronizationRunning = true;

                    string? thumbprint =
                        OutOfOfficeSyncService
                            .FindServerAuthentication();


                    // SERVER SYNCHRONIZATION

                    if (!string.IsNullOrWhiteSpace(thumbprint))
                    {
                        await OutOfOfficeSyncService.RunScheduledAsync(
                            thumbprint,
                            global::Calendar.App.WriteSyncLog);

                        return;
                    }


                    // CLIENT SYNCHRONIZATION

                    bool synchronized =
                        await SyncSignedInUserOooAsync();

                    if (synchronized &&
                        CalendarPage.Visibility == Visibility.Visible)
                    {
                        await LoadCalendarFromDatabaseAsync();
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"OOO synchronization failed: {ex.Message}");
                }
                finally
                {
                    synchronizationRunning = false;
                }
            };

            syncTimer.Start();

            Closed += (_, _) =>
            {
                syncTimer.Stop();
            };
        }

        // =====================================================
        // AUTOMATIC OOO STATUS REFRESH
        // =====================================================

        private void StartOooStatusRefreshTimer()
        {
            DispatcherTimer statusTimer = new()
            {
                Interval = TimeSpan.FromSeconds(5)
            };

            bool refreshing = false;

            statusTimer.Tick += async (_, _) =>
            {
                if (refreshing ||
                    !HasAdminAccess ||
                    !OooAdminPanel.IsEnabled ||
                    AdminEntraIdPage.Visibility != Visibility.Visible)
                {
                    return;
                }

                try
                {
                    refreshing = true;

                    await LoadOooConfigurationAsync(
                        loadSettings: false);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"OOO status refresh failed: {ex.Message}");
                }
                finally
                {
                    refreshing = false;
                }
            };

            statusTimer.Start();

            Closed += (_, _) =>
            {
                statusTimer.Stop();
            };
        }

        // =====================================================
        // AUTOMATIC CENTRAL CALENDAR REFRESH
        // =====================================================

        private void StartCentralCalendarRefreshTimer()
        {
            DispatcherTimer timer = new()
            {
                Interval = TimeSpan.FromSeconds(15)
            };

            bool refreshing = false;

            DateTime? lastDisplayedAttempt = null;

            timer.Tick += async (_, _) =>
            {
                if (refreshing ||
                    _accountActionInProgress ||
                    CalendarPage.Visibility != Visibility.Visible ||
                    System.Windows.Application.Current.Windows
                        .OfType<Window>()
                        .Any(window =>
                            window != this &&
                            window.IsVisible))
                {
                    return;
                }

                try
                {
                    refreshing = true;

                    using CentralCalendarDbContext database = new();

                    EntraConfiguration? configuration =
                        await database.entraConfigurations
                            .AsNoTracking()
                            .SingleOrDefaultAsync(item => item.Id == 1);

                    if (configuration == null ||
                        !configuration.LastOooAttemptUtc.HasValue ||
                        !configuration.LastOooResult.HasValue)
                    {
                        return;
                    }

                    if (configuration.LastOooResult.Value is not (0 or 2))
                    {
                        return;
                    }

                    if (lastDisplayedAttempt ==
                        configuration.LastOooAttemptUtc)
                    {
                        return;
                    }

                    await LoadCalendarFromDatabaseAsync();

                    lastDisplayedAttempt =
                        configuration.LastOooAttemptUtc;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"Calendar refresh failed: {ex.Message}");
                }
                finally
                {
                    refreshing = false;
                }
            };

            timer.Start();

            Closed += (_, _) =>
            {
                timer.Stop();
            };
        }

        public MainWindow()
        {
            InitializeComponent();

            Loaded += Mainwindow_Loaded;

            Title = $"{LocalizationService.Get("AppName")} " +
                    $"{VersionService.CurrentVersion}";

            SettingsVersionText.Text = VersionService.CurrentVersion;

            LanguageComboBox.ItemsSource = LocalizationService.Languages;

            LanguageComboBox.SelectedValue = LocalizationService.CurrentLanguagesCode;

            // Start at the Monday of the current week.
            _startDate = StartOfWeek(DateTime.Today);

            // CreateTestUsers();

            SearchResultsList.ItemsSource =
                _searchResults;

            _searchTimer.Interval =
                TimeSpan.FromMilliseconds(350);

            _searchTimer.Tick +=
                SearchTimer_Tick;

            ApplyPersonalSettings("en", "System");

            Closing += (_, args) =>
            {
                if (_isSavingPersonalSettings)
                {
                    args.Cancel = true;
                }
            };

            // LoadCalendar();
#if DEBUG
            StartOooSynchronizationTimer();
#endif

            StartOooStatusRefreshTimer();
            StartCentralCalendarRefreshTimer();

        }

        //language //

        // =====================================================
        // APPLY PERSONAL SETTINGS
        // =====================================================

        private void ApplyPersonalSettings(
            string? languageCode,
            string? theme)
        {
            _isApplyingPersonalSettings = true;

            try
            {
                string selectedLanguage =
                    LocalizationService.Languages
                        .FirstOrDefault(language =>
                            string.Equals(
                                language.Code,
                                languageCode,
                                StringComparison.OrdinalIgnoreCase))
                        ?.Code ?? "en";

                string selectedTheme =
                    theme is "Light" or "Dark" or "System"
                        ? theme
                        : "System";


                // Apply language.

                LocalizationService.SetLanguage(
                    selectedLanguage);

                LanguageComboBox.SelectedValue =
                    selectedLanguage;


                // Apply appearance.

                ThemeService.SetTheme(
                    selectedTheme);

                foreach (ComboBoxItem item
                         in AppearanceComboBox.Items)
                {
                    if (item.Tag?.ToString() == selectedTheme)
                    {
                        AppearanceComboBox.SelectedItem = item;

                        break;
                    }
                }


                // Update application title.

                Title =
                    $"{LocalizationService.Get("AppName")} " +
                    $"{VersionService.CurrentVersion}";
            }
            finally
            {
                _isApplyingPersonalSettings = false;
            }
        }

        // =====================================================
        // SAVE PERSONAL SETTINGS
        // =====================================================

        private async Task SavePersonalSettingsAsync(
            string? languageCode = null,
            string? theme = null)
        {
            if (!_isAuthenticated ||
                _isApplyingPersonalSettings ||
                _isSavingPersonalSettings)
            {
                return;
            }

            _isSavingPersonalSettings = true;

            string previousLanguage =
                LocalizationService.CurrentLanguagesCode;

            string previousTheme =
                ThemeService.CurrentTheme;

            LanguageComboBox.IsEnabled = false;

            AppearanceComboBox.IsEnabled = false;

            try
            {
                // Apply the selected settings.

                ApplyPersonalSettings(
                    languageCode ?? previousLanguage,
                    theme ?? previousTheme);


                using CentralCalendarDbContext database = new();


                // =================================================
                // MICROSOFT ENTRA ID USER
                // =================================================

                if (_currentEntraUserId is int userId)
                {
                    User? user =
                        await database.Users
                            .SingleOrDefaultAsync(item =>
                                item.Id == userId &&
                                item.IsActive);

                    if (user == null)
                    {
                        throw new UnauthorizedAccessException(
                            LocalizationService.Get(
                                "NotSignedIn"));
                    }

                    if (languageCode != null)
                    {
                        user.LanguageCode =
                            LocalizationService.CurrentLanguagesCode;
                    }

                    if (theme != null)
                    {
                        user.Theme =
                            ThemeService.CurrentTheme;
                    }
                }


                // =================================================
                // LOCAL ADMINISTRATOR
                // =================================================

                else if (_isLocalAdministrator &&
                         _currentLocalAdministratorId
                             is int administratorId)
                {
                    LocalAdministrator? administrator =
                        await database.LocalAdministrators
                            .SingleOrDefaultAsync(item =>
                                item.Id == administratorId &&
                                item.IsEnabled);

                    if (administrator == null)
                    {
                        throw new UnauthorizedAccessException(
                            LocalizationService.Get(
                                "NotSignedIn"));
                    }

                    if (languageCode != null)
                    {
                        administrator.LanguageCode =
                            LocalizationService.CurrentLanguagesCode;
                    }

                    if (theme != null)
                    {
                        administrator.Theme =
                            ThemeService.CurrentTheme;
                    }
                }
                else
                {
                    throw new UnauthorizedAccessException(
                        LocalizationService.Get(
                            "NotSignedIn"));
                }


                // Save settings to the central database.

                await database.SaveChangesAsync();

                UpdateAdminAccess();
            }
            catch (Exception ex)
            {
                // Restore the previous settings if saving fails.

                ApplyPersonalSettings(
                    previousLanguage,
                    previousTheme);

                UpdateAdminAccess();

                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                LanguageComboBox.IsEnabled = true;

                AppearanceComboBox.IsEnabled = true;

                _isSavingPersonalSettings = false;
            }
        }

        private async void LanguageComboBox_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e)
        {
            if (!_isAuthenticated ||
                _isApplyingPersonalSettings ||
                _isSavingPersonalSettings)
            {
                return;
            }

            if (LanguageComboBox.SelectedValue
                is not string languageCode)
            {
                return;
            }

            await SavePersonalSettingsAsync(
                languageCode: languageCode);
        }

        private async void AppearanceComboBox_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e)
        {
            if (!_isAuthenticated ||
                _isApplyingPersonalSettings ||
                _isSavingPersonalSettings)
            {
                return;
            }

            if (AppearanceComboBox.SelectedItem
                is not ComboBoxItem selectedItem)
            {
                return;
            }

            if (selectedItem.Tag is not string theme)
            {
                return;
            }

            await SavePersonalSettingsAsync(
                theme: theme);
        }

        // Search //
        private void SearchTextBox_TextChanged(
            object sender,
            TextChangedEventArgs e)
        {
            SearchPlaceholder.Visibility =
                string.IsNullOrWhiteSpace(
                    SearchTextBox.Text)

                    ? Visibility.Visible
                    : Visibility.Collapsed;


            _searchTimer.Stop();


            if (string.IsNullOrWhiteSpace(
                SearchTextBox.Text))
            {
                _searchResults.Clear();

                NoSearchResultsPanel.Visibility =
                    Visibility.Collapsed;

                return;
            }


            _searchTimer.Start();
        }

        private async void SearchTimer_Tick(
            object? sender,
            EventArgs e)
        {
            _searchTimer.Stop();

            await SearchDatabaseAsync(
                SearchTextBox.Text.Trim());
        }

        private async Task SearchDatabaseAsync(
        string searchText)
        {
            _searchResults.Clear();

            if (string.IsNullOrWhiteSpace(searchText))
            {
                NoSearchResultsPanel.Visibility =
                    Visibility.Collapsed;

                return;
            }


            DateTime today =
                DateTime.Today;


            try
            {
                using CentralCalendarDbContext database =
                    new CentralCalendarDbContext();


                // =====================================================
                // EMPLOYEES
                // =====================================================

                var employees =
                    await database.Users
                        .Where(user =>
                            user.IsActive &&
                            user.DisplayName.Contains(searchText))
                        .OrderBy(user =>
                            user.DisplayName)
                        .Take(20)
                        .ToListAsync();


                foreach (User employee in employees)
                {
                    var upcomingEntries =
                        await database.CalendarEntries
                            .Where(entry =>
                                entry.UserId == employee.Id &&
                                entry.Date >= today)
                            .OrderBy(entry =>
                                entry.Date)
                            .Take(5)
                            .ToListAsync();


                    string description;

                    if (upcomingEntries.Count == 0)
                    {
                        description =
                            "No upcoming calendar entries.";
                    }
                    else
                    {
                        description =
                            string.Join(
                                "  •  ",
                                upcomingEntries.Select(
                                    entry =>
                                        $"{entry.Date:dd-MM-yyyy}: {entry.StatusCode}"));
                    }


                    _searchResults.Add(
                        new SearchResultItem
                        {
                            Type = "Employee",
                            Title = employee.DisplayName,
                            Description = description,

                            Icon = "\uE77B",

                            UserId = employee.Id
                        });
                }


                // =====================================================
                // PUBLIC HOLIDAYS
                // ONLY TODAY / FUTURE
                // =====================================================

                var holidays =
                    await database.PublicHolidays
                        .Where(holiday =>
                            holiday.IsActive &&
                            holiday.Date >= today &&
                            holiday.Name.Contains(searchText))
                        .OrderBy(holiday =>
                            holiday.Date)
                        .Take(20)
                        .ToListAsync();


                foreach (PublicHoliday holiday in holidays)
                {
                    _searchResults.Add(
                        new SearchResultItem
                        {
                            Type = "Public Holiday",
                            Title = holiday.Name,

                            Description =
                                "Public holiday",

                            Date = holiday.Date,

                            DateText =
                                holiday.Date.ToString(
                                    "dd MMMM yyyy"),

                            Icon = "\uE787"
                        });
                }


                // =====================================================
                // COMPANY EVENTS
                // ONLY TODAY / FUTURE
                // =====================================================

                var events =
                    await database.CompanyEvents
                        .Where(companyEvent =>
                            companyEvent.IsActive &&
                            companyEvent.Date >= today &&
                            (
                                companyEvent.Title.Contains(searchText) ||
                                (
                                    companyEvent.Description != null &&
                                    companyEvent.Description.Contains(searchText)
                                )
                            ))
                        .OrderBy(companyEvent =>
                            companyEvent.Date)
                        .Take(20)
                        .ToListAsync();


                foreach (CompanyEvent companyEvent in events)
                {
                    _searchResults.Add(
                        new SearchResultItem
                        {
                            Type = "Company Event",

                            Title =
                                companyEvent.Title,

                            Description =
                                companyEvent.Description
                                ?? "Company event",

                            Date =
                                companyEvent.Date,

                            DateText =
                                companyEvent.Date.ToString(
                                    "dd MMMM yyyy"),

                            Icon = "\uECA5"
                        });
                }


                // =====================================================
                // NOTHING FOUND
                // =====================================================

                NoSearchResultsPanel.Visibility =
                    _searchResults.Count == 0

                        ? Visibility.Visible
                        : Visibility.Collapsed;
            }
            catch (Exception)
            {
                _searchResults.Clear();

                NoSearchResultsPanel.Visibility =
                    Visibility.Visible;
            }
        }

        // ============================================================
        // CALENDAR
        // ============================================================

        private void LoadCalendar()
        {
            PeriodText.Text =
                $"{_startDate:dd MMM yyyy} - {_startDate.AddDays(DaysVisible - 1):dd MMM yyyy}";

            CreateDateColumns();
            CreateCalendarDays();

            ICollectionView view =
                CollectionViewSource.GetDefaultView(_employees);

            view.GroupDescriptions.Clear();

            // Later these groups will come from the Admin Panel.
            view.GroupDescriptions.Add(
                new PropertyGroupDescription(nameof(EmployeeCalendarRow.Department)));

            CalendarGrid.ItemsSource = view;
        }

        private void CreateDateColumns()
        {
            // Keep Employee column.
            while (CalendarGrid.Columns.Count > 1)
            {
                CalendarGrid.Columns.RemoveAt(1);
            }

            for (int i = 0; i < DaysVisible; i++)
            {
                DateTime date = _startDate.AddDays(i);

                var column = new DataGridTemplateColumn
                {
                    Header = CreateDateHeader(date),
                    Width = 78
                };

                var template = new DataTemplate();

                var borderFactory =
                    new FrameworkElementFactory(typeof(Border));

                borderFactory.SetValue(
                    Border.PaddingProperty,
                    new Thickness(3));

                borderFactory.SetBinding(
                    Border.BackgroundProperty,
                    new Binding($"Days[{i}].Background"));

                var textFactory =
                    new FrameworkElementFactory(typeof(TextBlock));

                textFactory.SetValue(
                    TextBlock.HorizontalAlignmentProperty,
                    HorizontalAlignment.Center);

                textFactory.SetValue(
                    TextBlock.VerticalAlignmentProperty,
                    VerticalAlignment.Center);

                textFactory.SetValue(
                    TextBlock.FontSizeProperty,
                    11.0);

                textFactory.SetBinding(
                    TextBlock.TextProperty,
                    new Binding($"Days[{i}].Status"));

                borderFactory.AppendChild(textFactory);

                template.VisualTree = borderFactory;

                column.CellTemplate = template;

                CalendarGrid.Columns.Add(column);
            }
        }

        // ============================================================
        // Admin Panel
        // ============================================================

        private void ShowAdminHome()
        {
            AdminDetailPanel.Visibility =
                 Visibility.Collapsed;

            AdminHomePanel.Visibility =
                Visibility.Visible;
        }

        private void ShowAdminDetail(
                string titleKey,
                string descriptionKey,
                string icon)
        {
            AdminHomePanel.Visibility =
                Visibility.Collapsed;

            AdminDetailPanel.Visibility =
                Visibility.Visible;

            AdminDetailTitle.Text =
                LocalizationService.Get(titleKey);

            AdminDetailDescription.Text =
                LocalizationService.Get(descriptionKey);

            AdminDetailHeading.Text =
                LocalizationService.Get(titleKey);

            AdminDetailIcon.Text =
                icon;

            AdminDetailMessage.Text =
                LocalizationService.Get(
                    "AdminComingSoon");
        }

        // admin buttons //

        private void AdminBackButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            ShowAdminHome();
        }

        private async void AdminBrandingButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            await LoadBrandingEditorAsync();

            AdminPage.Visibility = Visibility.Collapsed;
            AdminBrandingPage.Visibility = Visibility.Visible;
        }

        private void AdminBrandingBackButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            AdminBrandingPage.Visibility = Visibility.Collapsed;
            AdminPage.Visibility = Visibility.Visible;
        }

        private void BrandingColorTextBox_TextChanged(
    object sender,
    System.Windows.Controls.TextChangedEventArgs e)
        {
            if (BrandingPrimaryColorTextBox == null ||
                BrandingAccentColorTextBox == null)
            {
                return;
            }

            UpdateBrandingColorPreviews();
        }

        private void BrandingChooseLogoButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            OpenFileDialog dialog = new()
            {
                Title = LocalizationService.Get("ChooseLogo"),

                Filter =
                "Supported Image Files (*.jpg;*.jpeg;*.png;*.svg)|*.jpg;*.jpeg;*.png;*.svg|" +
                "PNG files |*.png" +
                "JPEG files |*.jpg;*.jpeg|" +
                "SVG files |*.svg|",

                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            try
            {
                byte[] data =
                    File.ReadAllBytes(dialog.FileName);

                string fileName =
                    Path.GetFileName(dialog.FileName);

                _brandingLogoData = data;
                _brandingLogoFileName = fileName;
                _brandingLogoContentType =
                    GetLogoContentType(fileName);

                BrandingLogoPreview.Source =
                    CreateLogoImageSource(
                        _brandingLogoData,
                        _brandingLogoContentType);

                BrandingLogoFileNameText.Text =
                    fileName;

            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    LocalizationService.Get("LogoLoadError") + "\n\n" + ex.Message,
                    "Central calendar",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void BrandingDefaultLogoButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            _brandingLogoData = null;
            _brandingLogoFileName = null;
            _brandingLogoContentType = null;
            BrandingLogoPreview.Source =
                CreateDefaultLogoImageSource();
            BrandingLogoFileNameText.Text =
                LocalizationService.Get("DefaultLogo");
        }

        private void BrandingPrimaryColorButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            ColorPickerWindow colorPicker =
                new(
                    BrandingPrimaryColorTextBox.Text)
                {
                    Owner = this
                };

            if (colorPicker.ShowDialog() == true)
            {
                BrandingPrimaryColorTextBox.Text =
                    colorPicker.SelectedColorHex;
            }
        }

        private void BrandingAccentColorButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            ColorPickerWindow colorPicker =
                new(
                    BrandingAccentColorTextBox.Text)
                {
                    Owner = this
                };
            if (colorPicker.ShowDialog() == true)
            {
                BrandingAccentColorTextBox.Text =
                    colorPicker.SelectedColorHex;
            }
        }

        private async void AdminUsersButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            await LoadUsersAndAdministratorsAsync();

            AdminPage.Visibility = Visibility.Collapsed;
            AdminUserPage.Visibility = Visibility.Visible;
        }

        private void AdminUsersBackButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            AdminUserPage.Visibility = Visibility.Collapsed;
            AdminPage.Visibility = Visibility.Visible;
        }

        private async void AdminGroupsButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            try
            {
                AdminPage.Visibility =
                    Visibility.Collapsed;

                AdminGroupsPage.Visibility =
                    Visibility.Visible;

                await LoadAdminGroupsAsync();
            }
            catch (Exception ex)
            {
                AdminGroupsPage.Visibility =
                    Visibility.Collapsed;

                AdminPage.Visibility =
                    Visibility.Visible;

                string message =
                    $"{ex.GetType().Name}\n\n" +
                    $"{ex.Message}";

                if (ex.InnerException != null)
                {
                    message +=
                        $"\n\nInner exception:\n" +
                        $"{ex.InnerException.Message}";
                }

                MessageBox.Show(
                    message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void AdminGroupsBackButton_Click(object sender, RoutedEventArgs e)
        {
            AdminGroupsPage.Visibility = Visibility.Collapsed;
            AdminPage.Visibility = Visibility.Visible;
        }

        private async Task LoadAdminGroupsAsync()
        {
            using CentralCalendarDbContext database = new();

            List<CalendarGroup> groups =
                await database.calendarGroups
                    .AsNoTracking()
                    .OrderByDescending(group => group.IsActive)
                    .ThenBy(group => group.DisplayName)
                    .ToListAsync();

            AdminGroupsDataGrid.ItemsSource =
                groups;


            EntraConfiguration? configuration =
                await database.entraConfigurations
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        item => item.Id == 1);


            if (configuration?.LastGroupSyncAt == null)
            {
                GroupsLastSyncText.Text =
                    LocalizationService.Get("NeverSynced");
            }
            else
            {
                GroupsLastSyncText.Text =
                    $"{LocalizationService.Get("LastSync")}: " +
                    $"{configuration.LastGroupSyncAt.Value.ToLocalTime():g}";
            }
        }

        private async void SaveGroupsButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!HasAdminAccess)
            {
                return;
            }

            Button? saveButton = sender as Button;

            try
            {
                if (saveButton != null)
                {
                    saveButton.IsEnabled = false;
                }

                Mouse.OverrideCursor = Cursors.Wait;

                AdminGroupsDataGrid.CommitEdit(
                    DataGridEditingUnit.Cell, true);

                AdminGroupsDataGrid.CommitEdit(
                    DataGridEditingUnit.Row, true);

                if (AdminGroupsDataGrid.ItemsSource
                    is not IEnumerable<CalendarGroup> groups)
                {
                    return;
                }

                using CentralCalendarDbContext database = new();

                foreach (CalendarGroup row in groups)
                {
                    CalendarGroup? databaseGroup =
                        await database.calendarGroups
                            .FirstOrDefaultAsync(
                                group => group.Id == row.Id);

                    if (databaseGroup == null)
                    {
                        continue;
                    }

                    databaseGroup.IsVisibleInCalendar =
                        row.IsVisibleInCalendar;

                    databaseGroup.ModifiedAt =
                        DateTime.UtcNow;
                }

                await database.SaveChangesAsync();

                EntraConfiguration? configuration =
                    await database.entraConfigurations
                        .AsNoTracking()
                        .FirstOrDefaultAsync(item => item.Id == 1);

                bool hasVisibleGroups =
                    await database.calendarGroups.AnyAsync(
                        group =>
                            group.IsActive &&
                            group.IsVisibleInCalendar);

                if (configuration != null &&
                    configuration.IsEnabled &&
                    hasVisibleGroups)
                {
                    IntPtr windowHandle =
                        new WindowInteropHelper(this).Handle;

                    EntraGraphService entraService =
                        new(configuration, windowHandle);

                    await entraService.SyncVisibleGroupMembersAsync();
                }

                await LoadAdminGroupsAsync();

                await LoadCalendarFromDatabaseAsync();

                MessageBox.Show(
                    LocalizationService.Get("GroupsSaved"),
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor = null;

                if (saveButton != null)
                {
                    saveButton.IsEnabled = true;
                }
            }
        }


        private async void AdminStatusesButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            try
            {
                await LoadCalendarStatusesAsync();
                AdminPage.Visibility = Visibility.Collapsed;
                AdminStatusesPage.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error
                );
            }
        }

        private void AdminStatusesBackButton_Click(
            object sender, RoutedEventArgs e)
        {
            AdminStatusesPage.Visibility = Visibility.Collapsed;
            AdminPage.Visibility = Visibility.Visible;
        }

        private async Task LoadCalendarStatusesAsync()
        {
            using CentralCalendarDbContext database = new();

            CalendarStatusesDataGrid.ItemsSource =
                await database.CalendarStatuses
                    .AsNoTracking()
                    .OrderBy(status => status.SortOrder)
                    .ThenBy(status => status.Code)
                    .ToListAsync();
        }

        private void CalendarStatusesDataGrid_SelectionChanged(
    object sender,
    SelectionChangedEventArgs e)
        {
            if (CalendarStatusesDataGrid.SelectedItem
                is not CalendarStatus status)
            {
                return;
            }

            StatusCodeTextBox.Text =
                status.Code;

            StatusDisplayNameTextBox.Text =
                status.DisplayName;

            StatusDescriptionTextBox.Text =
                status.Description ?? "";

            StatusBackgroundColorTextBox.Text =
                status.BackgroundColor;

            StatusForegroundColorTextBox.Text =
                status.ForegroundColor;

            StatusActiveCheckBox.IsChecked =
                status.IsActive;

            StatusSelectableCheckBox.IsChecked =
                status.IsSelectable;

            StatusSortOrderTextBox.Text =
                status.SortOrder.ToString();

            // Systeemstatuscode beschermen.
            StatusCodeTextBox.IsReadOnly =
                status.IsSystemStatus;

            UpdateStatusPreview();
        }

        private void StatusBackgroundColorButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            ColorPickerWindow picker =
                new(
                    StatusBackgroundColorTextBox.Text)
                {
                    Owner = this
                };

            if (picker.ShowDialog() == true)
            {
                StatusBackgroundColorTextBox.Text =
                    picker.SelectedColorHex;

                UpdateStatusPreview();
            }
        }

        private void StatusForegroundColorButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            ColorPickerWindow picker =
                new(
                    StatusForegroundColorTextBox.Text)
                {
                    Owner = this
                };

            if (picker.ShowDialog() == true)
            {
                StatusForegroundColorTextBox.Text =
                    picker.SelectedColorHex;

                UpdateStatusPreview();
            }
        }

        private void StatusColorTextBox_TextChanged(
    object sender,
    TextChangedEventArgs e)
        {
            UpdateStatusPreview();
        }

        private void UpdateStatusPreview()
        {
            if (StatusPreview == null ||
                StatusPreviewText == null)
            {
                return;
            }

            if (TryParseColor(
                StatusBackgroundColorTextBox.Text,
                out Color backgroundColor))
            {
                StatusPreview.Background =
                    new SolidColorBrush(backgroundColor);
            }

            if (TryParseColor(
                StatusForegroundColorTextBox.Text,
                out Color foregroundColor))
            {
                StatusPreviewText.Foreground =
                    new SolidColorBrush(foregroundColor);
            }

            StatusPreviewText.Text =
                string.IsNullOrWhiteSpace(
                    StatusCodeTextBox.Text)
                    ? "STATUS"
                    : StatusCodeTextBox.Text.Trim();
        }

        private async void SaveStatusButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            if (CalendarStatusesDataGrid.SelectedItem
                is not CalendarStatus selectedStatus)
            {
                return;
            }

            string code =
                StatusCodeTextBox.Text.Trim();

            string name =
                StatusDisplayNameTextBox.Text.Trim();

            string background =
                StatusBackgroundColorTextBox.Text.Trim();

            string foreground =
                StatusForegroundColorTextBox.Text.Trim();


            if (string.IsNullOrWhiteSpace(code) ||
                string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(
                    LocalizationService.Get(
                        "StatusCodeAndNameRequired"),
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            if (!TryParseColor(background, out _) ||
                !TryParseColor(foreground, out _))
            {
                MessageBox.Show(
                    LocalizationService.Get(
                        "InvalidStatusColor"),
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            if (!int.TryParse(
                StatusSortOrderTextBox.Text,
                out int sortOrder))
            {
                MessageBox.Show(
                    LocalizationService.Get(
                        "InvalidSortOrder"),
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            using CentralCalendarDbContext database = new();

            CalendarStatus? status =
                await database.CalendarStatuses
                    .FirstOrDefaultAsync(
                        item => item.Id ==
                            selectedStatus.Id);

            if (status == null)
            {
                return;
            }


            if (!status.IsSystemStatus)
            {
                status.Code = code;
            }

            status.DisplayName = name;
            status.Description =
                StatusDescriptionTextBox.Text.Trim();

            status.BackgroundColor = background;
            status.ForegroundColor = foreground;

            status.IsActive =
                StatusActiveCheckBox.IsChecked == true;

            status.IsSelectable =
                StatusSelectableCheckBox.IsChecked == true;

            status.SortOrder = sortOrder;
            status.ModifiedAt = DateTime.UtcNow;


            await database.SaveChangesAsync();

            await LoadCalendarStatusesAsync();
        }

        private async void AddStatusButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            using CentralCalendarDbContext database = new();

            int nextSortOrder =
                await database.CalendarStatuses
                    .AnyAsync()
                    ? await database.CalendarStatuses
                        .MaxAsync(status => status.SortOrder) + 10
                    : 10;

            CalendarStatus status =
                new()
                {
                    Code = $"NEW{nextSortOrder}",
                    DisplayName =
                        LocalizationService.Get("NewStatus"),
                    BackgroundColor = "#E5E7EB",
                    ForegroundColor = "#111827",
                    IsActive = true,
                    IsSelectable = true,
                    IsSystemStatus = false,
                    SortOrder = nextSortOrder,
                    CreatedAt = DateTime.UtcNow
                };

            database.CalendarStatuses.Add(status);

            await database.SaveChangesAsync();

            await LoadCalendarStatusesAsync();
        }

        // Public Holiday

        private async void AdminHolidaysButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            try
            {
                await LoadPublicHolidayAdminPageAsync();
                AdminPage.Visibility = Visibility.Collapsed;
                AdminPublicHolidayPage.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private async Task LoadPublicHolidayAdminPageAsync()
        {
            await PublicHolidaySyncService
                .EnsureCountriesAsync();

            using CentralCalendarDbContext database = new();

            List<PublicHolidayCountry> countries =
                await database.PublicHolidayCountries
                .AsNoTracking()
                .OrderBy(country => country.CountryName)
                .ToListAsync();

            HolidayCountriesDataGrid.ItemsSource = countries;
            BlockingCountryComboBox.ItemsSource = countries;

            PublicHolidayCountry? blockingCountry =
                countries.FirstOrDefault(country => country.IsBlockingCountry);

            if (blockingCountry != null)
            {
                BlockingCountryComboBox.SelectedValue =
                    blockingCountry.CountryCode;
            }

            int currentYear = DateTime.Today.Year;

            DateTime startDate = new(currentYear, 1, 1);
            DateTime endDate = startDate.AddYears(2);

            PublicHolidaysDataGrid.ItemsSource =
                await database.PublicHolidays
                    .AsNoTracking()
                    .Where(holiday =>
                        holiday.Date >= startDate &&
                        holiday.Date < endDate)
                    .OrderBy(holiday => holiday.Date)
                    .ThenBy(holiday => holiday.CountryCode)
                    .ThenBy(holiday => holiday.Name)
                    .ToListAsync();
        }

        private void AdminPublicHolidaysBackButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            AdminPublicHolidayPage.Visibility = Visibility.Collapsed;
            AdminPage.Visibility = Visibility.Visible;
        }

        private async void SaveHolidayCountriesButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            HolidayCountriesDataGrid.CommitEdit(DataGridEditingUnit.Cell,
                true);

            HolidayCountriesDataGrid.CommitEdit(DataGridEditingUnit.Row,
                true);

            if (HolidayCountriesDataGrid.ItemsSource
                is not IEnumerable<PublicHolidayCountry> rows)
            {
                return;
            }

            string? blockingCountryCode =
                BlockingCountryComboBox.SelectedValue
                ?.ToString();

            List<PublicHolidayCountry> rowList = rows.ToList();

            if (!string.IsNullOrWhiteSpace(blockingCountryCode))
            {
                PublicHolidayCountry? blocking =
                    rowList.FirstOrDefault(country =>
                        country.CountryCode ==
                        blockingCountryCode);


                if (blocking == null ||
                    !blocking.IsSelected)
                {
                    MessageBox.Show(
                        LocalizationService.Get(
                            "BlockingCountryMustBeSelected"),
                        LocalizationService.Get("AppName"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);

                    return;
                }
            }


            try
            {
                using CentralCalendarDbContext database = new();

                List<PublicHolidayCountry> databaseCountries =
                    await database.PublicHolidayCountries
                        .ToListAsync();


                // Eerst overal blocking uitzetten.
                foreach (PublicHolidayCountry country
                         in databaseCountries)
                {
                    country.IsBlockingCountry = false;
                }

                await database.SaveChangesAsync();


                // Daarna selectie + één blocking country opslaan.
                foreach (PublicHolidayCountry country
                         in databaseCountries)
                {
                    PublicHolidayCountry? row =
                        rowList.FirstOrDefault(item =>
                            item.Id == country.Id);

                    if (row == null)
                    {
                        continue;
                    }


                    country.IsSelected =
                        row.IsSelected;

                    country.IsBlockingCountry =
                        row.IsSelected &&
                        country.CountryCode ==
                        blockingCountryCode;
                }


                await database.SaveChangesAsync();


                await LoadPublicHolidayAdminPageAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

            private async void SyncPublicHolidaysButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            try
            {
                Mouse.OverrideCursor =
                    Cursors.Wait;


                // Eerst de huidige checkbox-selecties opslaan.
                HolidayCountriesDataGrid.CommitEdit(
                    DataGridEditingUnit.Cell,
                    true);

                HolidayCountriesDataGrid.CommitEdit(
                    DataGridEditingUnit.Row,
                    true);


                int currentYear = DateTime.Today.Year;

                int count = 0;

                for (int year = currentYear;
                     year <= currentYear + 1;
                     year++)
                {
                    count += await PublicHolidaySyncService
                        .SyncSelectedCountriesAsync(year);
                }


                await LoadPublicHolidayAdminPageAsync();


                MessageBox.Show(
                    $"{LocalizationService.Get("PublicHolidaySyncComplete")} {count}",
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{LocalizationService.Get("PublicHolidaySyncError")}\n\n" +
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }

        }


        // Events 
        private async void AdminEventsButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            try
            {
                await LoadCompanyEventsAsync();

                AdminPage.Visibility = Visibility.Collapsed;
                AdminCompanyEventsPage.Visibility = Visibility.Visible;
            }
            catch(Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error
                    );
            }
        }

        private void AdminCompanyEventsBackButton_Click(Object sender, RoutedEventArgs e)
        {
            AdminCompanyEventsPage.Visibility = Visibility.Collapsed;

            AdminPage.Visibility = Visibility.Visible;
        }

        private async Task LoadCompanyEventsAsync()
        {
            using CentralCalendarDbContext database = new();

            CompanyEventsDataGrid.ItemsSource =
                await database.CompanyEvents
                .AsNoTracking()
                .OrderByDescending(item => item.IsActive)
                .ThenBy(item => item.Date)
                .ThenBy(item => item.Title)
                .ToListAsync();
        }

        private void CompanyEventsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CompanyEventsDataGrid.SelectedItem is not CompanyEvent companyEvent)
            {
                return;
            }

            _selectedCompanyEventId = companyEvent.Id;

            _isCreatingCompanyEvent = false;

            CompanyEventTitleTextBox.Text = companyEvent.Title;

            CompanyEventDatePicker.SelectedDate = companyEvent.Date;

            CompanyEventDescriptionTextBox.Text = companyEvent.Description ?? "";

            CompanyEventActiveCheckBox.IsChecked = companyEvent.IsActive;

        }

        private void AddCompanyEventButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            CompanyEventsDataGrid.SelectedItem =
                null;

            _selectedCompanyEventId =
                null;

            _isCreatingCompanyEvent =
                true;

            CompanyEventTitleTextBox.Clear();

            CompanyEventDescriptionTextBox.Clear();

            CompanyEventDatePicker.SelectedDate =
                DateTime.Today;

            CompanyEventActiveCheckBox.IsChecked =
                true;

            CompanyEventTitleTextBox.Focus();
        }

        private async void SaveCompanyEventButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            string title =
                CompanyEventTitleTextBox.Text.Trim();

            if (string.IsNullOrWhiteSpace(title))
            {
                MessageBox.Show(
                    LocalizationService.Get(
                        "CompanyEventTitleRequired"),
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            if (CompanyEventDatePicker.SelectedDate
                is not DateTime eventDate)
            {
                MessageBox.Show(
                    LocalizationService.Get(
                        "CompanyEventDateRequired"),
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            try
            {
                using CentralCalendarDbContext database = new();


                if (_isCreatingCompanyEvent ||
                    _selectedCompanyEventId == null)
                {
                    CompanyEvent companyEvent =
                        new()
                        {
                            Title =
                                title,

                            Description =
                                string.IsNullOrWhiteSpace(
                                    CompanyEventDescriptionTextBox.Text)
                                    ? null
                                    : CompanyEventDescriptionTextBox.Text.Trim(),

                            Date =
                                eventDate.Date,

                            IsActive =
                                CompanyEventActiveCheckBox.IsChecked == true
                        };


                    database.CompanyEvents.Add(
                        companyEvent);
                }
                else
                {
                    CompanyEvent? companyEvent =
                        await database.CompanyEvents
                            .FirstOrDefaultAsync(item =>
                                item.Id ==
                                _selectedCompanyEventId.Value);


                    if (companyEvent == null)
                    {
                        return;
                    }


                    companyEvent.Title =
                        title;

                    companyEvent.Description =
                        string.IsNullOrWhiteSpace(
                            CompanyEventDescriptionTextBox.Text)
                            ? null
                            : CompanyEventDescriptionTextBox.Text.Trim();

                    companyEvent.Date =
                        eventDate.Date;

                    companyEvent.IsActive =
                        CompanyEventActiveCheckBox.IsChecked == true;
                }


                await database.SaveChangesAsync();


                _selectedCompanyEventId =
                    null;

                _isCreatingCompanyEvent =
                    false;


                await LoadCompanyEventsAsync();


                ClearCompanyEventEditor();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{LocalizationService.Get("CompanyEventSaveError")}\n\n" +
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void ClearCompanyEventEditor()
        {
            CompanyEventTitleTextBox.Clear();

            CompanyEventDescriptionTextBox.Clear();

            CompanyEventDatePicker.SelectedDate =
                null;

            CompanyEventActiveCheckBox.IsChecked =
                true;

            CompanyEventsDataGrid.SelectedItem =
                null;
        }

        //entra

        private async void AdminEntraButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            try
            {
                await LoadEntraConfigurationAsync();
                await LoadOooConfigurationAsync();
                AdminPage.Visibility = Visibility.Collapsed;
                AdminEntraIdPage.Visibility = Visibility.Visible;
            }
            catch(Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void AdminEntraIdBackButton_Click(object sender, RoutedEventArgs e)
        {
            AdminEntraIdPage.Visibility = Visibility.Collapsed;
            AdminPage.Visibility = Visibility.Visible;
        }

        private async Task LoadEntraConfigurationAsync()
        {
            using CentralCalendarDbContext database = new();

            EntraConfiguration? configuration = await database.entraConfigurations
                .AsNoTracking()
                .FirstOrDefaultAsync();

            if (configuration == null)
            {
                EntraEnabledCheckBox.IsChecked = false;
                EntraTenantIdTextBox.Text = "";
                EntraClientIdTextBox.Text = "";
                EntraLastGroupSyncText.Text = "";
                SsoEnabledCheckBox.IsChecked = false;
                SsoDomainJoinedCheckBox.IsChecked = false;
                SsoEntraJoinedCheckBox.IsChecked = false;
                SsoHybridJoinedCheckBox.IsChecked = false;

                await LoadSsoDeviceInformationAsync();

                return;
            }

            EntraEnabledCheckBox.IsChecked = configuration.IsEnabled;
            SsoEnabledCheckBox.IsChecked = configuration.SsoEnabled;
            SsoDomainJoinedCheckBox.IsChecked = configuration.SsoDomainJoinedEnabled;
            SsoEntraJoinedCheckBox.IsChecked = configuration.SsoEntraJoinedEnabled;
            SsoHybridJoinedCheckBox.IsChecked = configuration.SsoHybridJoinedEnabled;

            await LoadSsoDeviceInformationAsync();
            EntraTenantIdTextBox.Text = configuration.TenantId;
            EntraClientIdTextBox.Text = configuration.ClientId;
            EntraLastGroupSyncText.Text =
                configuration.LastGroupSyncAt.HasValue

                    ? $"{LocalizationService.Get("LastGroupSync")}: " +
                      configuration.LastGroupSyncAt.Value
                        .ToLocalTime()
                        .ToString("g", CultureInfo.CurrentCulture)

                      : LocalizationService.Get("NeverSynchronized");
        }

        private async Task LoadSsoDeviceInformationAsync()
        {
            WindowsJoinInformation information =
                await WindowsJoinService
                    .GetJoinInformationAsync();

            SsoDeviceStatusText.Text =
                $"Join type: {information.JoinType}\n" +
                $"Domain Joined: {information.DomainJoined}\n" +
                $"Entra Joined: {information.EntraJoined}\n" +
                $"Azure AD PRT: {information.AzureAdPrt}\n" +
                $"Domain: {information.DomainName}\n" +
                $"Tenant: {information.TenantName}\n" +
                $"Tenant ID: {information.TenantId}";
        }

        // =====================================================
        // LOAD OUT OF OFFICE CONFIGURATION
        // =====================================================

        private async Task LoadOooConfigurationAsync(
            bool loadSettings = true)
        {
            using CentralCalendarDbContext database = new();

            EntraConfiguration? configuration =
                await database.entraConfigurations
                    .AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == 1);

            if (loadSettings)
            {
                OooSyncEnabledCheckBox.IsChecked =
                    configuration?.OooSyncEnabled ?? false;

                OooImportNotesCheckBox.IsChecked =
                    configuration?.OooImportNotes ?? false;

                OooIntervalComboBox.SelectedValue =
                    (configuration?.OooSyncIntervalMinutes ?? 5)
                        .ToString(CultureInfo.InvariantCulture);
            }

            OooLastAttemptText.Text =
                $"{LocalizationService.Get("OooLastAttempt")}: " +
                FormatOooDate(configuration?.LastOooAttemptUtc);

            OooLastSuccessText.Text =
                $"{LocalizationService.Get("OooLastSuccess")}: " +
                FormatOooDate(configuration?.LastOooSuccessUtc);

            string statusKey;

            if (configuration == null ||
                !configuration.IsEnabled ||
                !configuration.OooSyncEnabled)
            {
                statusKey = "OooSyncOff";
            }
            else if (
                configuration.OooSyncRequestedUtc.HasValue &&
                (
                    !configuration.LastOooAttemptUtc.HasValue ||

                    configuration.OooSyncRequestedUtc.Value >
                    configuration.LastOooAttemptUtc.Value
                ))
            {
                statusKey = "OooSyncQueued";
            }
            else if (!configuration.LastOooAttemptUtc.HasValue)
            {
                statusKey = "NeverSynchronized";
            }
            else
            {
                statusKey = configuration.LastOooResult switch
                {
                    0 => "OooSyncOk",

                    2 => "OooSyncIncomplete",

                    1 => "OooSyncFailed",

                    _ => "OooSyncUnfinished"
                };
            }

            OooStatusText.Text =
                $"{LocalizationService.Get("OooSyncStatus")}: " +
                LocalizationService.Get(statusKey);
        }


        // =====================================================
        // FORMAT SYNCHRONIZATION DATE
        // =====================================================

        private static string FormatOooDate(DateTime? value)
        {
            if (!value.HasValue)
            {
                return LocalizationService.Get(
                    "NeverSynchronized");
            }

            return DateTime.SpecifyKind(
                    value.Value,
                    DateTimeKind.Utc)
                .ToLocalTime()
                .ToString("g", CultureInfo.CurrentCulture);
        }


        // =====================================================
        // SAVE OUT OF OFFICE SETTINGS
        // =====================================================

        private async void SaveOooSettingsButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            await RunOooAdminActionAsync(async () =>
            {
                using CentralCalendarDbContext database = new();

                EntraConfiguration? configuration =
                    await database.entraConfigurations
                        .SingleOrDefaultAsync(item => item.Id == 1);

                if (configuration == null)
                {
                    throw new InvalidOperationException(
                        LocalizationService.Get("EntraNotConfigured"));
                }

                bool enabled =
                    OooSyncEnabledCheckBox.IsChecked == true;

                if (enabled && !configuration.IsEnabled)
                {
                    throw new InvalidOperationException(
                        LocalizationService.Get("EntraNotEnabled"));
                }

                configuration.OooSyncEnabled = enabled;

                configuration.OooImportNotes =
                    OooImportNotesCheckBox.IsChecked == true;

                configuration.OooSyncIntervalMinutes =
                    int.TryParse(
                        OooIntervalComboBox.SelectedValue?.ToString(),
                        out int interval)

                    ? Math.Clamp(interval, 1, 15)

                    : 5;

                configuration.OooSyncRequestedUtc =
                    enabled ? DateTime.UtcNow : null;

                configuration.ModifiedAt =
                    DateTime.UtcNow;

                await database.SaveChangesAsync();

                await LoadOooConfigurationAsync();
            });
        }

        // =====================================================
        // REQUEST IMMEDIATE SYNCHRONIZATION
        // =====================================================

        private async void SyncOooNowButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            await RunOooAdminActionAsync(async () =>
            {
                using CentralCalendarDbContext database = new();

                EntraConfiguration? configuration =
                    await database.entraConfigurations
                        .SingleOrDefaultAsync(item => item.Id == 1);

                if (configuration == null ||
                    !configuration.IsEnabled ||
                    !configuration.OooSyncEnabled)
                {
                    throw new InvalidOperationException(
                        LocalizationService.Get("OooSyncOff"));
                }

                // Send synchronization request to central server.

                configuration.OooSyncRequestedUtc =
                    DateTime.UtcNow;

                await database.SaveChangesAsync();

                await LoadOooConfigurationAsync(
                    loadSettings: false);
            });
        }

        // =====================================================
        // REFRESH SYNCHRONIZATION STATUS
        // =====================================================

        private async void RefreshOooStatusButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            await RunOooAdminActionAsync(async () =>
            {
                await LoadOooConfigurationAsync(
                    loadSettings: false);
            });
        }


        // =====================================================
        // ADMIN ACTION AND ERROR HANDLING
        // =====================================================

        private async Task RunOooAdminActionAsync(
            Func<Task> action)
        {
            if (!HasAdminAccess ||
                !OooAdminPanel.IsEnabled)
            {
                return;
            }

            try
            {
                OooAdminPanel.IsEnabled = false;

                Mouse.OverrideCursor = Cursors.Wait;

                await action();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor = null;

                OooAdminPanel.IsEnabled = true;
            }
        }

        private async void SaveEntraConfigurationButton_Click(object sender, RoutedEventArgs e)
        {
            if (!HasAdminAccess)
            {
                return;
            }

            string tenantId = EntraTenantIdTextBox.Text.Trim();
            string clientId = EntraClientIdTextBox.Text.Trim();

            if(!Guid.TryParse(tenantId, out _))
            {
                MessageBox.Show(
                    LocalizationService.Get("InvalidTenantId"),
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            if(!Guid.TryParse(clientId, out _))
            {
                MessageBox.Show(
                    LocalizationService.Get("InvalidCleintId"),
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            using CentralCalendarDbContext database = new();

            EntraConfiguration? configuration = await database.entraConfigurations
                .FirstOrDefaultAsync();

            if(configuration == null)
            {
                configuration = new EntraConfiguration();

                database.entraConfigurations.Add(configuration);
            }

            configuration.IsEnabled = EntraEnabledCheckBox.IsChecked == true;
            configuration.SsoEnabled =
                configuration.IsEnabled &&
                SsoEnabledCheckBox.IsChecked == true;
            configuration.SsoDomainJoinedEnabled =
                SsoDomainJoinedCheckBox.IsChecked == true;
            configuration.SsoEntraJoinedEnabled =
                SsoEntraJoinedCheckBox.IsChecked == true;
            configuration.SsoHybridJoinedEnabled =
                SsoHybridJoinedCheckBox.IsChecked == true;
            configuration.TenantId = tenantId;
            configuration.ClientId = clientId;
            configuration.ModifiedAt = DateTime.UtcNow;

            await database.SaveChangesAsync();

            MessageBox.Show(
                LocalizationService.Get("EntraConfigurationSaved"),
                LocalizationService.Get("AppName"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private async void TestEntraConnectionButton_Click(object sender, RoutedEventArgs e)
        {
            string tenantId = EntraTenantIdTextBox.Text.Trim();
            string cleintId = EntraClientIdTextBox.Text.Trim();

            if (!Guid.TryParse(tenantId, out _) || !Guid.TryParse(cleintId, out _))
            {
                MessageBox.Show(
                    LocalizationService.Get("InvalidEntraConnfiguration"),
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                EntraConfiguration configuration =
                    new()
                    {
                        IsEnabled = true,
                        TenantId = tenantId,
                        ClientId = cleintId
                    };

                IntPtr windowHandle = new WindowInteropHelper(this).Handle;

                EntraGraphService entraService = new(configuration, windowHandle);

                EntraUserProfile profile = await entraService.TestConnectionAsync();

                EntraConnectionStatusText.Text =
                    $"{LocalizationService.Get("ConnectedAs")}: " +
                    $"{profile.DisplayName} " +
                    $"({profile.UserPrincipalName})";
                 
            } catch (Exception ex)
            {
                EntraConnectionStatusText.Text = LocalizationService.Get("EntraConnectionFaild");

                MessageBox.Show(
                    $"{LocalizationService.Get("ConnectedAs")}: " +
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            } finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        // =====================================================
        // ENTRA USER SYNCHRONIZATION
        // =====================================================

        private async void SyncEntraUsersButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!HasAdminAccess)
            {
                return;
            }

            Button? syncButton = sender as Button;

            try
            {
                if (syncButton != null)
                {
                    syncButton.IsEnabled = false;
                }

                Mouse.OverrideCursor = Cursors.Wait;

                using CentralCalendarDbContext database = new();

                EntraConfiguration? configuration =
                    await database.entraConfigurations
                        .AsNoTracking()
                        .FirstOrDefaultAsync(item => item.Id == 1);

                if (configuration == null ||
                    !configuration.IsEnabled)
                {
                    MessageBox.Show(
                        LocalizationService.Get("EntraNotEnabled"),
                        LocalizationService.Get("AppName"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);

                    return;
                }

                IntPtr windowHandle =
                    new WindowInteropHelper(this).Handle;

                EntraGraphService entraService =
                    new(configuration, windowHandle);

                int userCount =
                    await entraService.SyncUsersAsync();

                await LoadUsersAndAdministratorsAsync();

                await LoadCalendarFromDatabaseAsync();

                MessageBox.Show(
                    $"{LocalizationService.Get("SyncUsers")}: {userCount}",
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{LocalizationService.Get("UsersLoadError")}\n\n" +
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor = null;

                if (syncButton != null)
                {
                    syncButton.IsEnabled = true;
                }
            }
        }

        private async void SyncEntraGroupsButton_Click(object sneder, RoutedEventArgs e)
        {
            try
            {
                using CentralCalendarDbContext database = new();

                EntraConfiguration? configuration =
                    await database.entraConfigurations
                    .AsNoTracking()
                    .FirstOrDefaultAsync();

                if (configuration == null || !configuration.IsEnabled)
                {
                    MessageBox.Show(
                        LocalizationService.Get("EntraNotEnabled"),
                        LocalizationService.Get("AppName"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }
                Mouse.OverrideCursor = Cursors.Wait;
                IntPtr windowHandle = new WindowInteropHelper(this).Handle;
                EntraGraphService entraService = new(configuration, windowHandle);
                int GroupCount = await entraService.SyncGroupsAsync();
                await LoadAdminGroupsAsync();
                await LoadCalendarFromDatabaseAsync();

                MessageBox.Show(
                    $"{LocalizationService.Get("GroupSyncComplete")} " +
                    $"{GroupCount}",
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{LocalizationService.Get("GroupSyncFailed")}\n\n" +
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        // backup

        private void AdminBackupButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            AdminPage.Visibility = Visibility.Collapsed;
            AdminBackupRestorePage.Visibility = Visibility.Visible;
        }

        private void AdminBackupRestoreBackButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            AdminBackupRestorePage.Visibility = Visibility.Collapsed;
            AdminPage.Visibility = Visibility.Visible;
        }

        private async void CreateBackupButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            Microsoft.Win32.SaveFileDialog dialog =
                new()
                {
                    Title =
                        LocalizationService.Get(
                            "CreateBackup"),

                    Filter =
                        "SQL Server backup (*.bak)|*.bak",

                    DefaultExt =
                        ".bak",

                    AddExtension =
                        true,

                    FileName =
                        $"CentralCalendar_" +
                        $"{DateTime.Now:yyyyMMdd_HHmmss}.bak"
                };


            bool? result =
                dialog.ShowDialog(this);


            if (result != true)
            {
                return;
            }


            try
            {
                Mouse.OverrideCursor =
                    Cursors.Wait;


                await DatabaseBackupRestoreService
                    .CreateBackupAsync(
                        dialog.FileName);


                MessageBox.Show(
                    LocalizationService.Get(
                        "BackupCreatedSuccessfully"),
                    LocalizationService.Get(
                        "AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{LocalizationService.Get("BackupCreateFailed")}" +
                    $"{Environment.NewLine}{Environment.NewLine}" +
                    $"{ex.Message}",
                    LocalizationService.Get(
                        "AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor =
                    null;
            }
        }

        private async void SelectBackupButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            Microsoft.Win32.OpenFileDialog dialog =
                new()
                {
                    Title =
                        LocalizationService.Get(
                            "SelectBackup"),

                    Filter =
                        "SQL Server backup (*.bak)|*.bak",

                    DefaultExt =
                        ".bak",

                    CheckFileExists =
                        true,

                    Multiselect =
                        false
                };


            bool? result =
                dialog.ShowDialog(this);


            if (result != true)
            {
                return;
            }


            try
            {
                Mouse.OverrideCursor =
                    Cursors.Wait;


                DatabaseBackupInfo backupInfo =
                    await DatabaseBackupRestoreService
                        .GetBackupInfoAsync(
                            dialog.FileName);


                _selectedBackupFile =
                    dialog.FileName;


                SelectedBackupFileText.Text =
                    dialog.FileName;


                string backupDate =
                    backupInfo.BackupFinishDate
                        ?.ToLocalTime()
                        .ToString(
                            "g",
                            CultureInfo.CurrentCulture)
                    ??
                    "-";


                BackupInformationText.Text =
                    $"{LocalizationService.Get("Database")}: " +
                    $"{backupInfo.DatabaseName}" +
                    Environment.NewLine +
                    $"{LocalizationService.Get("BackupDate")}: " +
                    $"{backupDate}" +
                    Environment.NewLine +
                    $"{LocalizationService.Get("BackupSize")}: " +
                    $"{backupInfo.CompressedSizeMegabytes:N2} MB";


                RestoreBackupButton.IsEnabled =
                    backupInfo.DatabaseName.Equals(
                        "CentralCalendar",
                        StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                _selectedBackupFile =
                    null;


                RestoreBackupButton.IsEnabled =
                    false;


                BackupInformationText.Text =
                    "";


                MessageBox.Show(
                    $"{LocalizationService.Get("BackupReadFailed")}" +
                    $"{Environment.NewLine}{Environment.NewLine}" +
                    $"{ex.Message}",
                    LocalizationService.Get(
                        "AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor =
                    null;
            }
        }

        private async void RestoreBackupButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(
                _selectedBackupFile))
            {
                return;
            }


            MessageBoxResult confirmation =
                MessageBox.Show(
                    LocalizationService.Get(
                        "RestoreBackupConfirmation"),
                    LocalizationService.Get(
                        "AppName"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No);


            if (confirmation !=
                MessageBoxResult.Yes)
            {
                return;
            }


            try
            {
                Mouse.OverrideCursor =
                    Cursors.Wait;


                await DatabaseBackupRestoreService
                    .RestoreBackupAsync(
                        _selectedBackupFile);


                Mouse.OverrideCursor =
                    null;


                MessageBox.Show(
                    LocalizationService.Get(
                        "RestoreCompletedRestartRequired"),
                    LocalizationService.Get(
                        "AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);


                // Na restore niet verder werken met oude
                // in-memory/database state.
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{LocalizationService.Get("RestoreFailed")}" +
                    $"{Environment.NewLine}{Environment.NewLine}" +
                    $"{ex.Message}",
                    LocalizationService.Get(
                        "AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor =
                    null;
            }
        }

        //AdminUpdate

        private async void AdminUpdatesButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            try
            {
                await LoadUpdateSettingsAsync();

                AdminPage.Visibility = Visibility.Collapsed;
                AdminUpdatesPage.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void AdminUpdatesBackButton_Click(object sender, RoutedEventArgs e)
        {
            AdminUpdatesPage.Visibility = Visibility.Collapsed;
            AdminPage.Visibility = Visibility.Visible;
        }

        private async Task LoadUpdateSettingsAsync()
        {
            using CentralCalendarDbContext database = new();

            Calendar.Models.SystemInformation? systemInformation =
                await database.SystemInformation
                .AsNoTracking()
                .FirstOrDefaultAsync();

            if (systemInformation == null)
            {
                InstalledVersionText.Text =
                    CurrentClientVersion.ToString();
                LatestClientVersionTextBox.Text =
                    CurrentClientVersion.ToString();
                MinimumClientVersionTextBox.Text =
                    CurrentClientVersion.ToString();
                UpdateStatusText.Text =
                    LocalizationService.Get("UpdateStatusUnknown");

                return;
            }
            InstalledVersionText.Text =
                CurrentClientVersion.ToString();
            LatestClientVersionTextBox.Text =
                systemInformation.LatestClientVersion;
            MinimumClientVersionTextBox.Text =
                systemInformation.MinimumClientVersion;
            UpdateStatusText.Text =
                GetUpdateStatusText(systemInformation);
        }

        private string GetUpdateStatusText(Calendar.Models.SystemInformation systemInformation)
        {
            if (!Version.TryParse(systemInformation.LatestClientVersion, out Version? latestVersion))
            {
                return LocalizationService.Get("UpdateStatusUnknown");
            }

            if (!Version.TryParse(
        systemInformation.MinimumClientVersion,
        out Version? minimumVersion))
            {
                return LocalizationService.Get(
                    "UpdateStatusUnknown");
            }


            if (CurrentClientVersion <
                minimumVersion)
            {
                return LocalizationService.Get(
                    "UpdateRequired");
            }


            if (CurrentClientVersion <
                latestVersion)
            {
                return LocalizationService.Get(
                    "UpdateAvailable");
            }


            return LocalizationService.Get(
                "UpToDate");
        }

        private async void SaveUpdateSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            string latestVersionText =
                LatestClientVersionTextBox.Text.Trim();
            string minimumVersionText =
                MinimumClientVersionTextBox.Text.Trim();

            if(!Version.TryParse(latestVersionText, out Version? latestVersion))
            {
                MessageBox.Show(
            LocalizationService.Get(
                "InvalidLatestVersion"),
            LocalizationService.Get(
                "AppName"),
            MessageBoxButton.OK,
            MessageBoxImage.Warning);

                return;
            }
        }

        private async void CheckForUpdatesButton_Click( object sender, RoutedEventArgs e)
        {
            try
            {
                using CentralCalendarDbContext database = new();
                Calendar.Models.SystemInformation? systemInformation =
                    await database.SystemInformation
                    .AsNoTracking()
                    .FirstOrDefaultAsync();

                if (systemInformation == null)
                {
                    MessageBox.Show(
                LocalizationService.Get(
                    "UpdateInformationUnavailable"),
                LocalizationService.Get(
                    "AppName"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

                    return;
                }

                string status =
    GetUpdateStatusText(
        systemInformation);


                UpdateStatusText.Text =
                    status;


                MessageBoxImage icon =
                    status ==
                    LocalizationService.Get(
                        "UpToDate")

                        ? MessageBoxImage.Information

                        : MessageBoxImage.Warning;


                MessageBox.Show(
                    status,
                    LocalizationService.Get(
                        "AppName"),
                    MessageBoxButton.OK,
                    icon);
            } catch (Exception ex)
            {
                MessageBox.Show(
            $"{LocalizationService.Get("UpdateCheckFailed")}" +
            $"{Environment.NewLine}{Environment.NewLine}" +
            ex.Message,
            LocalizationService.Get(
                "AppName"),
            MessageBoxButton.OK,
            MessageBoxImage.Error);
            }
        }

        private async Task CheckClientVersionOnStartupAsync()
        {
            try
            {
                using CentralCalendarDbContext database =
                    new();


                Calendar.Models.SystemInformation? systemInformation =
                    await database.SystemInformation
                        .AsNoTracking()
                        .FirstOrDefaultAsync();


                if (systemInformation == null)
                {
                    return;
                }


                if (!Version.TryParse(
                        systemInformation.LatestClientVersion,
                        out Version? latestVersion) ||
                    !Version.TryParse(
                        systemInformation.MinimumClientVersion,
                        out Version? minimumVersion))
                {
                    return;
                }


                // =====================================================
                // REQUIRED UPDATE
                // =====================================================

                if (CurrentClientVersion <
                    minimumVersion)
                {
                    MessageBox.Show(
                        LocalizationService.Get(
                            "UpdateRequiredMessage"),
                        LocalizationService.Get(
                            "AppName"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);

                    return;
                }


                // =====================================================
                // OPTIONAL UPDATE
                // =====================================================

                if (CurrentClientVersion <
                    latestVersion)
                {
                    MessageBox.Show(
                        LocalizationService.Get(
                            "UpdateAvailableMessage"),
                        LocalizationService.Get(
                            "AppName"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            catch
            {
                // Een updatecheck mag de applicatie niet laten crashen
                // wanneer SQL tijdelijk niet bereikbaar is.
            }
        }

        // ============================================================
        // CALENDAR DAYS
        // ===========================================================

        private object CreateDateHeader(DateTime date)
        {
            var stack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center
            };

            stack.Children.Add(
                new TextBlock
                {
                    Text = date.ToString(
                        "dd-MMM-yy",
                        CultureInfo.InvariantCulture),

                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Center
                });

            stack.Children.Add(
                new TextBlock
                {
                    Text = date.ToString(
                        "ddd",
                        CultureInfo.InvariantCulture),

                    FontSize = 10,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = Brushes.DimGray
                });

            return stack;
        }

        private void CreateCalendarDays()
        {
            foreach (EmployeeCalendarRow employee in _employees)
            {
                employee.Days.Clear();

                for (int i = 0; i < DaysVisible; i++)
                {
                    DateTime date = _startDate.AddDays(i);

                    bool weekend =
                        date.DayOfWeek == DayOfWeek.Saturday ||
                        date.DayOfWeek == DayOfWeek.Sunday;

                    employee.Days.Add(
                        new CalendarDay
                        {
                            Date = date,
                            IsWeekend = weekend,
                            Status = ""
                        });
                }
            }

            // Temporary demo data.
            // Later this comes from the database.

            if (_employees.Count > 0)
            {
                SetDemoStatus(_employees[0], 0, "OFFICE");
                SetDemoStatus(_employees[0], 3, "HOME");
                SetDemoStatus(_employees[0], 4, "ABSENT");
            }

            if (_employees.Count > 1)
            {
                SetDemoStatus(_employees[1], 0, "HOME");
                SetDemoStatus(_employees[1], 3, "OFFICE");
                SetDemoStatus(_employees[1], 4, "HOLIDAY");
            }
        }

        private void SetDemoStatus(
            EmployeeCalendarRow employee,
            int dayIndex,
            string status)
        {
            if (dayIndex < 0 ||
                dayIndex >= employee.Days.Count)
            {
                return;
            }

            if (employee.Days[dayIndex].IsWeekend)
            {
                return;
            }

            employee.Days[dayIndex].Status = status;
        }

        // ============================================================
        // NAVIGATION
        // ============================================================

        private async void PreviousButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            _startDate = _startDate.AddDays(-CalendarDaysToShow);

            await LoadCalendarFromDatabaseAsync();
        }

        private async void NextButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            _startDate = _startDate.AddDays(CalendarDaysToShow);

            await LoadCalendarFromDatabaseAsync();
        }

        private async void TodayButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            DateTime today = DateTime.Today;
            _startDate = StartOfWeek(today);
            _updatingDatePicker = true;
            GoToDatePicker.SelectedDate = today;
            _updatingDatePicker = false;

            await LoadCalendarFromDatabaseAsync();
        }

        private async void RefreshButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            await LoadCalendarFromDatabaseAsync();
        }

        private static DateTime StartOfWeek(DateTime date)
        {
            int difference =
                (7 +
                 (date.DayOfWeek - DayOfWeek.Monday))
                % 7;

            return date.AddDays(-difference).Date;
        }

        private async void GoToDatePicker_SelectedDateChanged(
            object sender,
            SelectionChangedEventArgs e)
        {
            if (_updatingDatePicker)
            {
                return;
            }
            if (GoToDatePicker.SelectedDate.HasValue)
            {
                DateTime selectedDate = GoToDatePicker.SelectedDate.Value;
                _startDate = StartOfWeek(selectedDate);
                await LoadCalendarFromDatabaseAsync();
            }
        }

        // ============================================================
        // BUTTONS
        // ============================================================

        private void HideAllPages()
        {
            CalendarPage.Visibility = Visibility.Collapsed;

            HelpPage.Visibility = Visibility.Collapsed;

            SearchPage.Visibility = Visibility.Collapsed;

            SettingsPage.Visibility = Visibility.Collapsed;

            AdminPage.Visibility = Visibility.Collapsed;

            AdminBrandingPage.Visibility = Visibility.Collapsed;

            AdminUserPage.Visibility = Visibility.Collapsed;

            AdminGroupsPage.Visibility = Visibility.Collapsed;

            AdminStatusesPage.Visibility = Visibility.Collapsed;

            AdminPublicHolidayPage.Visibility = Visibility.Collapsed;

            AdminCompanyEventsPage.Visibility = Visibility.Collapsed;

            AdminEntraIdPage.Visibility = Visibility.Collapsed;

            AdminBackupRestorePage.Visibility = Visibility.Collapsed;

            AdminUpdatesPage.Visibility = Visibility.Collapsed;
        }

        private async void CalendarButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            try
            {
                HideAllPages();

                CalendarPage.Visibility =
                    Visibility.Visible;

                await LoadCalendarFromDatabaseAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void AdminButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!HasAdminAccess)
            {
                return;
            }

            HideAllPages();
            AdminPage.Visibility = Visibility.Visible;
            ShowAdminHome();
        }

        private async void SettingsButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            if (!_isAuthenticated)
            {
                return;
            }

            HideAllPages();

            SettingsPage.Visibility =
                Visibility.Visible;

            try
            {
                DelegationSettingsPanel.IsEnabled = false;

                await LoadCalendarDelegationSettingsAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                DelegationSettingsPanel.IsEnabled = true;
            }
        }

        // =====================================================
        // LOAD CALENDAR DELEGATION SETTINGS
        // =====================================================

        private async Task LoadCalendarDelegationSettingsAsync()
        {
            DelegationEmployeeComboBox.ItemsSource = null;

            DelegatedEmployeesListBox.ItemsSource = null;

            DelegationSettingsPanel.Visibility =
                Visibility.Collapsed;

            if (!_isAuthenticated ||
                _currentEntraUserId is not int ownerUserId)
            {
                return;
            }

            var (availableUsers, delegatedUsers) =
                await CalendarDelegationService
                    .GetDelegationSettingsAsync(ownerUserId);

            DelegationEmployeeComboBox.ItemsSource =
                availableUsers;

            DelegatedEmployeesListBox.ItemsSource =
                delegatedUsers;

            DelegationSettingsPanel.Visibility =
                Visibility.Visible;
        }


        // =====================================================
        // GRANT ACCESS
        // =====================================================

        private async void GrantCalendarAccessButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            await ChangeCalendarDelegationAsync(true);
        }


        // =====================================================
        // REVOKE ACCESS
        // =====================================================

        private async void RevokeCalendarAccessButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            await ChangeCalendarDelegationAsync(false);
        }


        // =====================================================
        // CHANGE DELEGATION
        // =====================================================

        private async Task ChangeCalendarDelegationAsync(
            bool grantAccess)
        {
            if (!_isAuthenticated ||
                _currentEntraUserId is not int ownerUserId ||
                !DelegationSettingsPanel.IsEnabled)
            {
                return;
            }

            User? selectedUser =
                grantAccess

                    ? DelegationEmployeeComboBox.SelectedItem as User

                    : DelegatedEmployeesListBox.SelectedItem as User;

            if (selectedUser == null)
            {
                MessageBox.Show(
                    LocalizationService.Get("SelectUserFirst"),
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            try
            {
                DelegationSettingsPanel.IsEnabled = false;

                Mouse.OverrideCursor = Cursors.Wait;

                await CalendarDelegationService
                    .SetDelegationAsync(
                        ownerUserId,
                        selectedUser.Id,
                        grantAccess);

                await LoadCalendarDelegationSettingsAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor = null;

                DelegationSettingsPanel.IsEnabled = true;
            }
        }

        private void SearchButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            HideAllPages();
            SearchPage.Visibility = Visibility.Visible;
        }

        private void HelpButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            HideAllPages();
            HelpPage.Visibility = Visibility.Visible;
        }

        private void VersionButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            AboutWindow aboutWindow = new()
            {
                Owner = this
            };
            aboutWindow.ShowDialog();
        }

        private async void NewEntryButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            if (!_isAuthenticated ||
                _currentEntraUserId is not int userId)
            {
                MessageBox.Show(
                    LocalizationService.Get("EmployeeSignInRequired"),
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            try
            {
                NewEntryWindow window = new(userId)
                {
                    Owner = this,
                    FlowDirection = this.FlowDirection
                };

                if (window.ShowDialog() == true)
                {
                    await LoadCalendarFromDatabaseAsync();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void AccountArea_MouseLeftButtonUp(
            object sender,
            System.Windows.Input.MouseButtonEventArgs e)
        {
            ShowAccountMenu();
        }

        private async void ShowAccountMenu()
        {
            if (_accountActionInProgress)
            {
                return;
            }

            _accountActionInProgress = true;

            try
            {
                ContextMenu menu = new()
                {
                    PlacementTarget = this,

                    Placement =
                        System.Windows.Controls.Primitives
                            .PlacementMode.MousePoint
                };

                menu.SetResourceReference(
                    Control.BackgroundProperty,
                    "SurfaceBrush");

                menu.SetResourceReference(
                    Control.ForegroundProperty,
                    "PrimaryTextBrush");


                // =====================================================
                // SIGN OUT
                // =====================================================

                if (_isAuthenticated)
                {
                    MenuItem signOutItem = new()
                    {
                        Header = LocalizationService.Get("SignOut")
                    };

                    signOutItem.Click += (_, _) =>
                    {
                        // Close the application to end the local session.
                        // Do not sign the user out of Windows or Microsoft 365.

                        Close();
                    };

                    menu.Items.Add(signOutItem);

                    menu.IsOpen = true;

                    return;
                }


                // =====================================================
                // CHECK ENTRA CONFIGURATION
                // =====================================================

                bool entraConfigured = false;

                try
                {
                    using CentralCalendarDbContext database = new();

                    entraConfigured =
                        await database.entraConfigurations
                            .AnyAsync(item =>
                                item.Id == 1 &&
                                item.IsEnabled &&
                                item.ClientId != "" &&
                                item.TenantId != "");
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        ex.Message,
                        LocalizationService.Get("AppName"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }


                // =====================================================
                // MICROSOFT SIGN-IN
                // =====================================================

                if (entraConfigured)
                {
                    MenuItem microsoftItem = new()
                    {
                        Header =
                            $"{LocalizationService.Get("SignIn")} - Microsoft"
                    };

                    microsoftItem.Click += async (_, _) =>
                    {
                        await SignInWithMicrosoftAsync();
                    };

                    menu.Items.Add(microsoftItem);

                    menu.Items.Add(new Separator());
                }


                // =====================================================
                // LOCAL ADMINISTRATOR
                // =====================================================

                MenuItem localAdminItem = new()
                {
                    Header = LocalizationService.Get("Locadmin")
                };

                localAdminItem.Click += async (_, _) =>
                {
                    await SignInLocalAdministratorAsync();
                };

                menu.Items.Add(localAdminItem);

                menu.IsOpen = true;
            }
            finally
            {
                _accountActionInProgress = false;
            }
        }

        // =====================================================
        // MICROSOFT SIGN-IN
        // =====================================================

        private async Task SignInWithMicrosoftAsync(bool automaticSso = false)
        {
            if (_isAuthenticated || _accountActionInProgress)
            {
                return;
            }

            _accountActionInProgress = true;

            try
            {
                Mouse.OverrideCursor = Cursors.Wait;

                using CentralCalendarDbContext database = new();

                EntraConfiguration? configuration =
                    await database.entraConfigurations
                        .AsNoTracking()
                        .FirstOrDefaultAsync(item => item.Id == 1);

                if (configuration == null ||
                    !configuration.IsEnabled)
                {
                    throw new InvalidOperationException(
                        LocalizationService.Get("EntraNotEnabled"));
                }

                IntPtr windowHandle =
                    new WindowInteropHelper(this).Handle;

                EntraGraphService entraService =
                    new(configuration, windowHandle);


                // Authenticate with Microsoft and retrieve
                // the identity of the signed-in user.

                EntraUserProfile? profile;

                if (automaticSso)
                {
                    profile =
                        await entraService.TryWindowsSsoAsync();

                    if (profile == null)
                    {
                        return;
                    }
                }
                else
                {
                    profile =
                        await entraService.TestConnectionAsync(
                            rememberSignIn: true);
                }

                if (!Guid.TryParse(profile.Id, out Guid objectId))
                {
                    throw new UnauthorizedAccessException(
                        "Invalid Microsoft Entra identity.");
                }

                string entraObjectId = objectId.ToString();


                // Match the authenticated identity to the
                // synchronized Central Calendar user.

                User? user =
                    await database.Users
                        .AsNoTracking()
                        .SingleOrDefaultAsync(item =>
                            item.EntraObjectId == entraObjectId &&
                            item.IsActive);

                if (user == null)
                {
                    throw new UnauthorizedAccessException(
                        "Your account has not been synchronized " +
                        "or is not enabled in Central Calendar.");
                }


                // Require an active Central Calendar role.

                bool hasActiveRole =
                    await database.UserRoles
                        .AnyAsync(item =>
                            item.UserId == user.Id &&
                            item.Role != null &&
                            item.Role.IsActive);

                if (!hasActiveRole)
                {
                    throw new UnauthorizedAccessException(
                        "No active Central Calendar role is assigned.");
                }


                // =====================================================
                // LOAD ADMINISTRATOR PERMISSIONS
                // =====================================================

                bool isAppAdministrator =
                    await database.UserRoles
                        .AnyAsync(item =>
                            item.UserId == user.Id &&
                            item.Role != null &&
                            item.Role.IsActive &&
                            item.Role.Code == "administrator");


                // =====================================================
                // LOAD PERSONAL SETTINGS
                // =====================================================

                ApplyPersonalSettings(
                    user.LanguageCode,
                    user.Theme);


                // =====================================================
                // SUCCESSFUL AUTHENTICATION
                // =====================================================

                _currentEntraUserId = user.Id;

                _currentLocalAdministratorId = null;

                _currentUserName =
                    string.IsNullOrWhiteSpace(user.DisplayName)
                        ? profile.DisplayName
                        : user.DisplayName;

                _isLocalAdministrator = false;

                _isEntraGlobalAdministrator = false;

                _isEntraAppAdministrator =
                    isAppAdministrator;

                _isAuthenticated = true;

                UpdateAdminAccess();

                await LoadCalendarFromDatabaseAsync();

                UpdateAdminAccess();
            }
            catch (Exception ex)
            {
                if (automaticSso)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"Automatic SSO failed: {ex.Message}");
                }
                else
                {
                    MessageBox.Show(
                        ex.Message,
                        LocalizationService.Get("AppName"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
            finally
            {
                Mouse.OverrideCursor = null;

                _accountActionInProgress = false;
            }
        }

        // =====================================================
        // LOCAL ADMINISTRATOR SIGN-IN
        // =====================================================

        private async Task SignInLocalAdministratorAsync()
        {
            if (_isAuthenticated || _accountActionInProgress)
            {
                return;
            }

            _accountActionInProgress = true;

            try
            {
                LocalAdminLoginWindow loginWindow = new()
                {
                    Owner = this
                };

                bool? result = loginWindow.ShowDialog();

                if (result != true)
                {
                    return;
                }

                using CentralCalendarDbContext database = new();

                if (loginWindow.AuthenticatedAdminId
                    is not int administratorId)
                {
                    return;
                }

                LocalAdministrator? administrator =
                    await database.LocalAdministrators
                        .AsNoTracking()
                        .SingleOrDefaultAsync(admin =>
                            admin.Id == administratorId &&
                            admin.IsEnabled &&
                            admin.LocalAdministratorRoles.Any(item =>
                                item.Role != null &&
                                item.Role.Code == "administrator" &&
                                item.Role.IsActive));

                if (administrator == null)
                {
                    throw new UnauthorizedAccessException(
                        "The account does not have the Administrator role.");
                }


                // =====================================================
                // LOAD PERSONAL SETTINGS
                // =====================================================

                ApplyPersonalSettings(
                    administrator.LanguageCode,
                    administrator.Theme);


                // =====================================================
                // SUCCESSFUL AUTHENTICATION
                // =====================================================

                _currentEntraUserId = null;

                _currentLocalAdministratorId =
                    administrator.Id;

                _isLocalAdministrator = true;

                _isEntraGlobalAdministrator = false;

                _isEntraAppAdministrator = false;

                _currentUserName =
                    loginWindow.AuthenticatedAdminDisplayName
                    ?? loginWindow.Username;

                _isAuthenticated = true;

                UpdateAdminAccess();


                // Synchronize own Microsoft 365 Out of Office.

                try
                {
                    await SyncSignedInUserOooAsync(
                        force: true,
                        allowInteractive: true);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        ex.Message,
                        LocalizationService.Get("OooSyncFailed"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }


                // Load updated calendar.

                await LoadCalendarFromDatabaseAsync();

                UpdateAdminAccess();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                _accountActionInProgress = false;
            }
        }

        private void UpdateAdminAccess()
        {
            AdminButton.Visibility =
                HasAdminAccess
                    ? Visibility.Visible
                    : Visibility.Collapsed;

            SettingsButton.Visibility =
                _isAuthenticated
                    ? Visibility.Visible
                    : Visibility.Collapsed;

            if (!_isAuthenticated)
            {
                LoggedInUserText.Text =
                    LocalizationService.Get("NotSignedIn");

                LoginTypeText.Text =
                    LocalizationService.Get("Localcalendar");

                return;
            }

            LoggedInUserText.Text =
                _currentUserName ?? "";

            if (_isLocalAdministrator)
            {
                LoginTypeText.Text =
                    LocalizationService.Get("Locadmin");
            }
            else if (HasAdminAccess)
            {
                LoginTypeText.Text =
                    $"{LocalizationService.Get("EntraId")} - Administrator";
            }
            else
            {
                LoginTypeText.Text =
                    LocalizationService.Get("EntraId");
            }
        }

        private static ImageSource CreateLogoImageSource(
                byte[] data,
                string? fileName)
        {
            string extension =
                Path.GetExtension(fileName ?? "")
                    .ToLowerInvariant();


            if (extension == ".svg")
            {
                return CreateSvgImageSource(data);
            }


            using MemoryStream stream =
                new(data);

            BitmapImage bitmap =
                new();

            bitmap.BeginInit();

            bitmap.CacheOption =
                BitmapCacheOption.OnLoad;

            bitmap.StreamSource =
                stream;

            bitmap.EndInit();

            bitmap.Freeze();

            return bitmap;
        }

        private static ImageSource CreateSvgImageSource(
    byte[] data)
        {
            string temporaryFile =
                Path.Combine(
                    Path.GetTempPath(),
                    $"CentralCalendar_{Guid.NewGuid():N}.svg");


            try
            {
                File.WriteAllBytes(
                    temporaryFile,
                    data);


                WpfDrawingSettings settings =
                    new();


                FileSvgReader reader =
                    new(settings);


                DrawingGroup drawing =
                    reader.Read(temporaryFile);


                DrawingImage image =
                    new(drawing);

                image.Freeze();

                return image;
            }
            finally
            {
                if (File.Exists(temporaryFile))
                {
                    try
                    {
                        File.Delete(temporaryFile);
                    }
                    catch
                    {
                        // Temporary file cleanup is non-critical.
                    }
                }
            }
        }

        private static ImageSource CreateDefaultLogoImageSource()
        {
            BitmapImage bitmap =
                new(
                    new Uri(
                        "pack://application:,,,/Images/Logo.png",
                        UriKind.Absolute));

            bitmap.Freeze();

            return bitmap;
        }

        private static string GetLogoContentType(
    string fileName)
        {
            return Path.GetExtension(fileName)
                .ToLowerInvariant() switch
            {
                ".png" => "image/png",
                ".jpg" => "image/jpeg",
                ".jpeg" => "image/jpeg",
                ".svg" => "image/svg+xml",

                _ => "application/octet-stream"
            };
        }

        private void UpdateBrandingColorPreviews()
        {
            if (TryParseColor(
                BrandingPrimaryColorTextBox.Text,
                out Color primaryColor))
            {
                BrandingPrimaryColorPreview.Background =
                    new SolidColorBrush(primaryColor);
            }


            if (TryParseColor(
                BrandingAccentColorTextBox.Text,
                out Color accentColor))
            {
                BrandingAccentColorPreview.Background =
                    new SolidColorBrush(accentColor);
            }
        }

        private static bool TryParseColor(
    string value,
    out Color color)
        {
            color = Colors.Transparent;

            try
            {
                object? converted =
                    ColorConverter.ConvertFromString(
                        value.Trim());

                if (converted is Color result)
                {
                    color = result;
                    return true;
                }
            }
            catch
            {
            }

            return false;
        }

        private void BrandingRestoreDefaultsButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            BrandingCompanyNameTextBox.Text = "Central calendar";

            BrandingPrimaryColorTextBox.Text = "#0B856D";
            BrandingAccentColorTextBox.Text = "#0097A7";

            // Gebruik dezelfde functionaliteit als de bestaande
            // "Use default logo"-knop.
            BrandingDefaultLogoButton_Click(sender, e);

            UpdateBrandingColorPreviews();
        }

        private async void BrandingSaveButton_Click(
    object sender,
    RoutedEventArgs e)
        {
            string companyName =
                BrandingCompanyNameTextBox.Text.Trim();

            string primaryColor =
                BrandingPrimaryColorTextBox.Text.Trim();

            string accentColor =
                BrandingAccentColorTextBox.Text.Trim();


            if (string.IsNullOrWhiteSpace(companyName))
            {
                MessageBox.Show(
                    LocalizationService.Get("CompanyNameRequired"),
                    LocalizationService.Get("CentralCalendar"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            if (!TryParseColor(
                primaryColor,
                out _))
            {
                MessageBox.Show(
                    LocalizationService.Get("PrimaryColorInvalid"),
                    LocalizationService.Get("CentralCalendar"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            if (!TryParseColor(
                accentColor,
                out _))
            {
                MessageBox.Show(
                    LocalizationService.Get("AccentColorInvalid"),
                    LocalizationService.Get("CentralCalendar"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            try
            {
                ApplicationBranding branding =
                    new()
                    {
                        Id = 1,

                        CompanyName = companyName,

                        LogoData = _brandingLogoData,
                        LogoFileName = _brandingLogoFileName,
                        LogoContentType = _brandingLogoContentType,

                        PrimaryColor = primaryColor,
                        AccentColor = accentColor
                    };


                await BrandingService.SaveAsync(
                    branding);


                ApplyBranding(
                    branding);


                MessageBox.Show(
                    LocalizationService.Get("BrandingSaved"),
                    LocalizationService.Get("CentralCalendar"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception)
            {
                MessageBox.Show(
                    LocalizationService.Get("BrandingSaveFailed"),
                    LocalizationService.Get("CentralCalendar"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void ApplyBranding(
    ApplicationBranding branding)
        {
            if (TryParseColor(
                branding.PrimaryColor,
                out Color primaryColor))
            {
                Application.Current.Resources["SidebarBrush"] =
                    new SolidColorBrush(primaryColor);
            }


            if (TryParseColor(
                branding.AccentColor,
                out Color accentColor))
            {
                Application.Current.Resources["AccentBrush"] =
                    new SolidColorBrush(accentColor);
            }


            if (branding.LogoData != null &&
                branding.LogoData.Length > 0)
            {
                CompanyLogoImage.Source =
                    CreateLogoImageSource(
                        branding.LogoData,
                        branding.LogoFileName);
            }
            else
            {
                CompanyLogoImage.Source =
                    CreateDefaultLogoImageSource();
            }


            Title =
                $"{branding.CompanyName} {VersionService.CurrentVersion}";
        }



        // ============================================================
        // TEMPORARY TEST USERS
        // ============================================================

        private void CreateTestUsers()
        {
            _employees.Add(
                new EmployeeCalendarRow
                {
                    DisplayName = "All",
                    Department = "All"
                });

            _employees.Add(
                new EmployeeCalendarRow
                {
                    DisplayName = "Kevin Verweij",
                    Department = "IT"
                });

            _employees.Add(
                new EmployeeCalendarRow
                {
                    DisplayName = "John Smith",
                    Department = "IT"
                });

            _employees.Add(
                new EmployeeCalendarRow
                {
                    DisplayName = "Lisa Johnson",
                    Department = "HR"
                });

            _employees.Add(
                new EmployeeCalendarRow
                {
                    DisplayName = "Michael Brown",
                    Department = "HR"
                });

            _employees.Add(
                new EmployeeCalendarRow
                {
                    DisplayName = "Emma Wilson",
                    Department = "Finance"
                });
        }
        private async void Mainwindow_Loaded(
            object sender,
            RoutedEventArgs e)
        {
            try
            {
#if DEBUG
                await DevelopmentAdminSeeder
                    .EnsureTestAdminAsync();
#endif

                await LoadCalendarFromDatabaseAsync();

                if (!_automaticSsoAttempted)
                {
                    _automaticSsoAttempted = true;

                    await SignInWithMicrosoftAsync(
                        automaticSso: true);
                }

                await CheckClientVersionOnStartupAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    LocalizationService.Get("AppName"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private async Task LoadCalendarFromDatabaseAsync()
        {
            await _calendarLoadGate.WaitAsync();

            try
            {
                await LoadCalendarCoreAsync();
            }
            finally
            {
                _calendarLoadGate.Release();
            }
        }

        private async Task LoadCalendarCoreAsync()
        {
            DateTime endDate =
                _startDate.AddDays(CalendarDaysToShow);


            using CentralCalendarDbContext database = new();


            // =====================================================
            // USERS
            // =====================================================

            List<User> users =
                await database.Users
                    .AsNoTracking()
                    .Where(user =>
                        user.IsActive &&
                        user.IsVisibleInCalendar)
                    .OrderBy(user => user.DisplayName)
                    .ToListAsync();

            // =====================================================
            // VISIBLE CALENDAR GROUPS
            // =====================================================

            List<CalendarGroup> visibleGroups =
                await database.calendarGroups
                    .AsNoTracking()
                    .Where(group =>
                        group.IsActive &&
                        group.IsVisibleInCalendar)
                    .OrderBy(group => group.DisplayName)
                    .ToListAsync();

            List<int> visibleGroupIds =
                visibleGroups
                    .Select(group => group.Id)
                    .ToList();

            List<CalendarGroupMember> groupMembers =
                await database.CalendarGroupMembers
                    .AsNoTracking()
                    .Where(member =>
                        visibleGroupIds.Contains(
                            member.CalendarGroupId))
                    .ToListAsync();


            // =====================================================
            // CALENDAR ENTRIES
            // =====================================================

            List<CalendarEntry> entries =
                await database.CalendarEntries
                    .AsNoTracking()
                    .Where(entry =>
                        entry.Date >= _startDate &&
                        entry.Date < endDate)
                    .ToListAsync();


            // =====================================================
            // STATUSES
            //
            // Ook inactive statussen laden.
            // Oude entries moeten namelijk zichtbaar blijven.
            // =====================================================

            List<CalendarStatus> statuses =
                await database.CalendarStatuses
                    .AsNoTracking()
                    .ToListAsync();


            Dictionary<string, CalendarStatus> statusByCode =
                statuses.ToDictionary(
                    status => status.Code,
                    StringComparer.OrdinalIgnoreCase);


            // =====================================================
            // PUBLIC HOLIDAY COUNTRIES
            //
            // Meerdere landen mogen zichtbaar zijn.
            // Slechts één land mag blocking zijn.
            // =====================================================

            List<PublicHolidayCountry> selectedHolidayCountries =
                await database.PublicHolidayCountries
                    .AsNoTracking()
                    .Where(country =>
                        country.IsSelected)
                    .OrderBy(country =>
                        country.CountryName)
                    .ToListAsync();


            List<string> selectedCountryCodes =
                selectedHolidayCountries
                    .Select(country =>
                        country.CountryCode)
                    .ToList();


            string? blockingCountryCode =
                selectedHolidayCountries
                    .Where(country =>
                        country.IsBlockingCountry)
                    .Select(country =>
                        country.CountryCode)
                    .FirstOrDefault();


            // =====================================================
            // PUBLIC HOLIDAYS
            //
            // Alleen geselecteerde landen worden weergegeven.
            // =====================================================

            List<PublicHoliday> publicHolidays =
                new();


            if (selectedCountryCodes.Count > 0)
            {
                publicHolidays =
                    await database.PublicHolidays
                        .AsNoTracking()
                        .Where(holiday =>
                            holiday.IsActive &&
                            holiday.Date >= _startDate &&
                            holiday.Date < endDate &&
                            selectedCountryCodes.Contains(
                                holiday.CountryCode))
                        .OrderBy(holiday =>
                            holiday.Date)
                        .ThenBy(holiday =>
                            holiday.CountryCode)
                        .ThenBy(holiday =>
                            holiday.Name)
                        .ToListAsync();
            }


            // =====================================================
            // ALL HOLIDAYS BY DATE
            //
            // Deze worden gebruikt voor de Public Holidays-rij.
            // =====================================================

            Dictionary<DateTime, List<PublicHoliday>> holidaysByDate =
                publicHolidays
                    .GroupBy(holiday =>
                        holiday.Date.Date)
                    .ToDictionary(
                        group => group.Key,
                        group => group.ToList());


            // =====================================================
            // BLOCKING HOLIDAYS BY DATE
            //
            // Alleen officiële feestdagen van het blocking country
            // worden aan employee-cellen als PUB doorgegeven.
            // =====================================================

            Dictionary<DateTime, PublicHoliday> holidayByDate =
                new();


            if (!string.IsNullOrWhiteSpace(
                blockingCountryCode))
            {
                holidayByDate =
                    publicHolidays
                        .Where(holiday =>
                            holiday.IsOfficialPublicHoliday &&
                            holiday.CountryCode.Equals(
                                blockingCountryCode,
                                StringComparison.OrdinalIgnoreCase))
                        .GroupBy(holiday =>
                            holiday.Date.Date)
                        .ToDictionary(
                            group => group.Key,
                            group => group.First());
            }


            // =====================================================
            // COMPANY EVENTS
            //
            // Deze staan los van personeel.
            // =====================================================

            List<CompanyEvent> companyEvents =
                await database.CompanyEvents
                    .AsNoTracking()
                    .Where(companyEvent =>
                        companyEvent.IsActive &&
                        companyEvent.Date >= _startDate &&
                        companyEvent.Date < endDate)
                    .OrderBy(companyEvent =>
                        companyEvent.Date)
                    .ThenBy(companyEvent =>
                        companyEvent.Title)
                    .ToListAsync();


            Dictionary<DateTime, List<CompanyEvent>> eventsByDate =
                companyEvents
                    .GroupBy(companyEvent =>
                        companyEvent.Date.Date)
                    .ToDictionary(
                        group => group.Key,
                        group => group.ToList());


            // =====================================================
            // ENTRY LOOKUP
            // =====================================================

            Dictionary<(int UserId, DateTime Date), CalendarEntry>
                entryByUserAndDate =
                    entries
                        .GroupBy(entry =>
                            (
                                entry.UserId,
                                entry.Date.Date
                            ))
                        .ToDictionary(
                            group => group.Key,
                            group => group
                                .OrderByDescending(
                                    entry =>
                                        entry.ModifiedAt ??
                                        entry.CreatedAt)
                                .First());

            // =====================================================
            // MICROSOFT 365 OUT OF OFFICE IMPORT
            // =====================================================

            List<OutOfOfficeSnapshot> outlookAbsences =
                await database.OutOfOfficeSnapshots
                .AsNoTracking()
                .ToListAsync();

            foreach (OutOfOfficeSnapshot absence in outlookAbsences)
            {
                for (int dayIndex = 0;
                     dayIndex < CalendarDaysToShow;
                     dayIndex++)
                {
                    DateTime date =
                        _startDate.AddDays(dayIndex).Date;

                    DateTime dayStartUtc =
                        date.ToUniversalTime();

                    DateTime dayEndUtc =
                        date.AddDays(1).ToUniversalTime();

                    bool isOutOfOffice;

                    if (absence.IsAlwaysEnabled)
                    {
                        isOutOfOffice =
                            date == DateTime.Today;
                    }
                    else
                    {
                        isOutOfOffice =
                            absence.StartUtc.HasValue &&
                            absence.EndUtc.HasValue &&
                            absence.StartUtc.Value < dayEndUtc &&
                            absence.EndUtc.Value > dayStartUtc;
                    }

                    if (!isOutOfOffice)
                    {
                        continue;
                    }

                    // Preserve manual calendar entries.

                    if (entryByUserAndDate.ContainsKey(
                            (absence.UserId, date)))
                    {
                        continue;
                    }

                    entryByUserAndDate.Add(
                        (absence.UserId, date),

                        new CalendarEntry
                        {
                            UserId = absence.UserId,

                            Date = date,

                            StatusCode = "MV",

                            Recurrence = "Once",

                            ModifiedAt = absence.LastCheckedUtc,

                            Notes =
                                string.IsNullOrWhiteSpace(absence.Notes)
                                    ? LocalizationService.Get("StatusLeave")
                                    : absence.Notes
                        });
                }
            }


            // =====================================================
            // BUILD ROWS
            // =====================================================

            List<CalendarEmployeeRowViewModel> rows =
                new();


            // =====================================================
            // PUBLIC HOLIDAYS ROW
            //
            // Deze rij bestaat altijd, ook als er geen employees zijn.
            // =====================================================

            CalendarEmployeeRowViewModel publicHolidayRow =
                new()
                {
                    UserID = 0,

                    DisplayName =
                        LocalizationService.Get(
                            "PublicHolidays"),

                    GroupName =
                        LocalizationService.Get(
                            "CalendarInformation")
                };


            for (int dayIndex = 0;
                 dayIndex < CalendarDaysToShow;
                 dayIndex++)
            {
                DateTime date =
                    _startDate
                        .AddDays(dayIndex)
                        .Date;


                CalendarDayCellViewModel cell =
                    new()
                    {
                        Date = date
                    };


                if (holidaysByDate.TryGetValue(
                    date,
                    out List<PublicHoliday>? holidays))
                {
                    List<string> holidayNames =
                        new();

                    List<string> holidayToolTips =
                        new();


                    foreach (PublicHoliday holiday in holidays)
                    {
                        holidayNames.Add(
                            $"{holiday.Name} ({holiday.CountryCode})");


                        holidayToolTips.Add(
                            $"{holiday.CountryCode} - {holiday.Name}");
                    }


                    cell.Text =
                        string.Join(
                            Environment.NewLine,
                            holidayNames);


                    cell.ToolTip =
                        string.Join(
                            Environment.NewLine,
                            holidayToolTips);


                    // PUB statuskleur gebruiken als die bestaat.
                    if (statusByCode.TryGetValue(
                        "PUB",
                        out CalendarStatus? pubStatus))
                    {
                        if (TryParseColor(
                            pubStatus.BackgroundColor,
                            out System.Windows.Media.Color backgroundColor))
                        {
                            cell.Background =
                                new System.Windows.Media.SolidColorBrush(
                                    backgroundColor);
                        }


                        if (TryParseColor(
                            pubStatus.ForegroundColor,
                            out System.Windows.Media.Color foregroundColor))
                        {
                            cell.Foreground =
                                new System.Windows.Media.SolidColorBrush(
                                    foregroundColor);
                        }
                    }
                }


                publicHolidayRow.Days.Add(
                    cell);
            }


            rows.Add(
                publicHolidayRow);


            // =====================================================
            // COMPANY EVENTS ROW
            //
            // Ook deze rij bestaat altijd.
            // =====================================================

            CalendarEmployeeRowViewModel companyEventRow =
                new()
                {
                    UserID = 0,

                    DisplayName =
                        LocalizationService.Get(
                            "CompanyEvents"),

                    GroupName =
                        LocalizationService.Get(
                            "CalendarInformation")
                };


            for (int dayIndex = 0;
                 dayIndex < CalendarDaysToShow;
                 dayIndex++)
            {
                DateTime date =
                    _startDate
                        .AddDays(dayIndex)
                        .Date;


                CalendarDayCellViewModel cell =
                    new()
                    {
                        Date = date
                    };


                if (eventsByDate.TryGetValue(
                    date,
                    out List<CompanyEvent>? events))
                {
                    cell.Text =
                        string.Join(
                            Environment.NewLine,
                            events.Select(
                                companyEvent =>
                                    companyEvent.Title));


                    cell.ToolTip =
                        string.Join(
                            Environment.NewLine +
                            Environment.NewLine,
                            events.Select(
                                companyEvent =>
                                    string.IsNullOrWhiteSpace(
                                        companyEvent.Description)

                                        ? companyEvent.Title

                                        : companyEvent.Title +
                                          Environment.NewLine +
                                          companyEvent.Description));
                }


                companyEventRow.Days.Add(
                    cell);
            }


            rows.Add(
                companyEventRow);


            // =====================================================
            // EMPLOYEE ROWS
            // =====================================================

            string allGroupName =
    LocalizationService.Get("All");

            string informationGroupName =
                LocalizationService.Get("CalendarInformation");

            HashSet<string> usedGroupNames =
                new(StringComparer.OrdinalIgnoreCase)
                {
        allGroupName,
        informationGroupName
                };

            Dictionary<int, string> groupNames = new();

            foreach (CalendarGroup group in visibleGroups)
            {
                string name =
                    string.IsNullOrWhiteSpace(group.DisplayName)
                        ? $"Group {group.Id}"
                        : group.DisplayName;

                while (!usedGroupNames.Add(name))
                {
                    name += $" ({group.Id})";
                }

                groupNames.Add(group.Id, name);
            }


            // =====================================================
            // CREATE EMPLOYEE ROWS
            // =====================================================

            foreach (User user in users)
            {
                CalendarEmployeeRowViewModel row =
                    new()
                    {
                        UserID = user.Id,

                        DisplayName = user.DisplayName,

                        GroupName = allGroupName
                    };

                for (int dayIndex = 0;
                     dayIndex < CalendarDaysToShow;
                     dayIndex++)
                {
                    DateTime date =
                        _startDate
                            .AddDays(dayIndex)
                            .Date;

                    CalendarDayCellViewModel cell =
                        CreateCalendarCell(
                            user.Id,
                            date,
                            entryByUserAndDate,
                            statusByCode,
                            holidayByDate);

                    row.Days.Add(cell);
                }

                // Every visible employee appears under All.

                rows.Add(row);
            }


            // =====================================================
            // CREATE ROWS FOR SELECTED ENTRA GROUPS
            // =====================================================

            Dictionary<int, CalendarEmployeeRowViewModel>
                employeeRowsById =
                    rows
                        .Where(row => row.UserID > 0)
                        .ToDictionary(row => row.UserID);

            foreach (CalendarGroup group in visibleGroups)
            {
                HashSet<int> memberIds =
                    groupMembers
                        .Where(member =>
                            member.CalendarGroupId == group.Id)
                        .Select(member => member.UserId)
                        .ToHashSet();

                foreach (User user in users)
                {
                    if (!memberIds.Contains(user.Id))
                    {
                        continue;
                    }

                    if (!employeeRowsById.TryGetValue(
                            user.Id,
                            out CalendarEmployeeRowViewModel? employeeRow))
                    {
                        continue;
                    }

                    CalendarEmployeeRowViewModel groupRow =
                        new()
                        {
                            UserID = employeeRow.UserID,

                            DisplayName =
                                employeeRow.DisplayName,

                            GroupName =
                                groupNames[group.Id],

                            Days =
                                employeeRow.Days
                        };

                    rows.Add(groupRow);
                }
            }


            // =====================================================
            // DYNAMIC DATE COLUMNS
            //
            // Jouw bestaande methode blijft intact.
            // =====================================================

            BuildCalendarDateColumns();


            // =====================================================
            // GROUPING
            //
            // Resultaat:
            //
            // Calendar information
            //   Public holidays
            //   Company events
            //
            // All
            //   Employees...
            // =====================================================

            ICollectionView view =
                CollectionViewSource.GetDefaultView(
                    rows);


            view.GroupDescriptions.Clear();


            PropertyGroupDescription groupDescription =
                new(nameof(CalendarEmployeeRowViewModel.GroupName));

            groupDescription.GroupNames.Add(
                informationGroupName);

            groupDescription.GroupNames.Add(
                allGroupName);

            foreach (CalendarGroup group in visibleGroups)
            {
                groupDescription.GroupNames.Add(
                    groupNames[group.Id]);
            }

            view.GroupDescriptions.Add(groupDescription);


            CalendarGrid.ItemsSource =
                view;


            // =====================================================
            // PERIOD
            // =====================================================

            DateTime lastDate =
                _startDate
                    .AddDays(CalendarDaysToShow - 1);


            PeriodText.Text =
                $"{_startDate.ToString(
                    "dd MMM yyyy",
                    CultureInfo.CurrentCulture)} - " +
                $"{lastDate.ToString(
                    "dd MMM yyyy",
                    CultureInfo.CurrentCulture)}";
        }

        private void ApplyCalendarDateHeaders(
    Dictionary<DateTime, List<PublicHoliday>> holidaysByDate,
    Dictionary<DateTime, List<CompanyEvent>> eventsByDate,
    string? blockingCountryCode)
        {
            for (int dayIndex = 0;
                 dayIndex < CalendarDaysToShow;
                 dayIndex++)
            {
                // Column 0 is Employee.
                // Daarom begint de eerste datum op column 1.
                int columnIndex =
                    dayIndex + 1;


                if (columnIndex >=
                    CalendarGrid.Columns.Count)
                {
                    break;
                }


                DateTime date =
                    _startDate
                        .AddDays(dayIndex)
                        .Date;


                CalendarGrid.Columns[columnIndex].Header =
                    CreateCalendarDateHeader(
                        date,
                        holidaysByDate,
                        eventsByDate,
                        blockingCountryCode);
            }
        }

        private object CreateCalendarDateHeader(
    DateTime date,
    Dictionary<DateTime, List<PublicHoliday>> holidaysByDate,
    Dictionary<DateTime, List<CompanyEvent>> eventsByDate,
    string? blockingCountryCode)
        {
            StackPanel panel =
                new()
                {
                    HorizontalAlignment =
                        HorizontalAlignment.Center,

                    Margin =
                        new Thickness(4)
                };


            // =====================================================
            // DAY
            // =====================================================

            TextBlock dayText =
                new()
                {
                    Text =
                        date.ToString(
                            "ddd",
                            CultureInfo.CurrentCulture),

                    FontWeight =
                        FontWeights.SemiBold,

                    HorizontalAlignment =
                        HorizontalAlignment.Center
                };


            panel.Children.Add(
                dayText);


            // =====================================================
            // DATE
            // =====================================================

            TextBlock dateText =
                new()
                {
                    Text =
                        date.ToString(
                            "dd MMM",
                            CultureInfo.CurrentCulture),

                    HorizontalAlignment =
                        HorizontalAlignment.Center
                };


            panel.Children.Add(
                dateText);


            // =====================================================
            // PUBLIC HOLIDAYS
            // =====================================================

            if (holidaysByDate.TryGetValue(
                date.Date,
                out List<PublicHoliday>? holidays))
            {
                foreach (PublicHoliday holiday in holidays)
                {
                    bool isBlocking =
                        !string.IsNullOrWhiteSpace(
                            blockingCountryCode) &&
                        holiday.CountryCode.Equals(
                            blockingCountryCode,
                            StringComparison.OrdinalIgnoreCase);


                    TextBlock holidayText =
                        new()
                        {
                            Text =
                                $"PUB {holiday.CountryCode}",

                            FontSize =
                                10,

                            FontWeight =
                                isBlocking
                                    ? FontWeights.Bold
                                    : FontWeights.Normal,

                            HorizontalAlignment =
                                HorizontalAlignment.Center,

                            ToolTip =
                                $"{holiday.CountryCode} - {holiday.Name}"
                        };


                    panel.Children.Add(
                        holidayText);
                }
            }


            // =====================================================
            // COMPANY EVENTS
            // =====================================================

            if (eventsByDate.TryGetValue(
                date.Date,
                out List<CompanyEvent>? companyEvents))
            {
                foreach (CompanyEvent companyEvent
                         in companyEvents)
                {
                    string tooltip =
                        companyEvent.Title;


                    if (!string.IsNullOrWhiteSpace(
                        companyEvent.Description))
                    {
                        tooltip +=
                            Environment.NewLine +
                            companyEvent.Description;
                    }


                    TextBlock eventText =
                        new()
                        {
                            Text =
                                companyEvent.Title,

                            FontSize =
                                10,

                            FontWeight =
                                FontWeights.SemiBold,

                            HorizontalAlignment =
                                HorizontalAlignment.Center,

                            TextAlignment =
                                TextAlignment.Center,

                            TextTrimming =
                                TextTrimming.CharacterEllipsis,

                            MaxWidth =
                                120,

                            ToolTip =
                                tooltip
                        };

                    panel.Children.Add(
                        eventText);
                }
            }


            return panel;
        }

        private CalendarDayCellViewModel CreateCalendarCell(
            int userId,
            DateTime date,
            Dictionary<(int UserId, DateTime Date), CalendarEntry>
                entries,
            Dictionary<string, CalendarStatus> statuses,
            Dictionary<DateTime, PublicHoliday> publicHolidays)
        {
            CalendarDayCellViewModel cell =
                new()
                {
                    Date = date
                };


            // =====================================================
            // PUBLIC HOLIDAY
            // =====================================================

            if (publicHolidays.TryGetValue(
                date,
                out PublicHoliday? holiday))
            {
                cell.IsPublicHoliday = true;

                cell.Text = "PUB";
                cell.ToolTip = holiday.Name;

                ApplyCalendarStatusToCell(
                    cell,
                    "PUB",
                    statuses);

                return cell;
            }


            // =====================================================
            // WEEKEND
            // =====================================================

            if (date.DayOfWeek == DayOfWeek.Saturday ||
                date.DayOfWeek == DayOfWeek.Sunday)
            {
                cell.IsWeekend = true;

                cell.Text = "Weekend";

                ApplyCalendarStatusToCell(
                    cell,
                    "Weekend",
                    statuses);

                return cell;
            }


            // =====================================================
            // NORMAL CALENDAR ENTRY
            // =====================================================

            if (!entries.TryGetValue(
                (userId, date),
                out CalendarEntry? entry))
            {
                return cell;
            }


            cell.CalendarEntryId =
                entry.Id > 0
                ? entry.Id
                : null;

            cell.Text = entry.StatusCode;

            cell.Notes =
                _isAuthenticated
                    ? entry.Notes
                    : null;

            if (entry.Id == 0 &&
                entry.ModifiedAt is DateTime lastSync &&
                lastSync < DateTime.UtcNow.AddMinutes(-20))
            {
                cell.Text += " ⚠";

                if (_isAuthenticated)
                {
                    cell.Notes =
                        $"{LocalizationService.Get("LastSync")}: " +
                        $"{FormatOooDate(lastSync)}\n\n" +
                        cell.Notes;
                }
            }

            if (!string.IsNullOrWhiteSpace(cell.Notes))
            {
                cell.Text += " •";

                cell.ToolTip =
                    $"{entry.StatusCode}\n{cell.Notes}";
            }
            else
            {
                cell.ToolTip = entry.StatusCode;
            }

            ApplyCalendarStatusToCell(
                cell,
                entry.StatusCode,
                statuses);


            return cell;
        }

        private void ApplyCalendarStatusToCell(
    CalendarDayCellViewModel cell,
    string statusCode,
    Dictionary<string, CalendarStatus> statuses)
        {
            if (!statuses.TryGetValue(
                statusCode,
                out CalendarStatus? status))
            {
                return;
            }


            if (TryParseColor(
                status.BackgroundColor,
                out Color backgroundColor))
            {
                cell.Background =
                    new SolidColorBrush(
                        backgroundColor);
            }


            if (TryParseColor(
                status.ForegroundColor,
                out Color foregroundColor))
            {
                cell.Foreground =
                    new SolidColorBrush(
                        foregroundColor);
            }


            if (string.IsNullOrWhiteSpace(cell.ToolTip))
            {
                cell.ToolTip =
                    status.DisplayName;
            }
        }

        private void BuildCalendarDateColumns()
        {
            while (CalendarGrid.Columns.Count > 1)
            {
                CalendarGrid.Columns.RemoveAt(
                    CalendarGrid.Columns.Count - 1);
            }


            for (int index = 0;
                 index < CalendarDaysToShow;
                 index++)
            {
                DateTime date =
                    _startDate.AddDays(index);

                CalendarGrid.Columns.Add(
                    CreateCalendarDateColumn(
                        date,
                        index));
            }
        }

        private void CalendarNoteCell_Click(
    object sender,
    MouseButtonEventArgs e)
        {
            if (!_isAuthenticated)
            {
                return;
            }

            if (sender is not Border border ||
                border.Tag is not CalendarDayCellViewModel cell ||
                string.IsNullOrWhiteSpace(cell.Notes))
            {
                return;
            }

            string employeeName =
                border.DataContext is CalendarEmployeeRowViewModel employee
                    ? employee.DisplayName
                    : "";

            e.Handled = true;

            MessageBox.Show(
                $"{employeeName}\n" +
                $"{cell.Date:dd MMMM yyyy}\n\n" +
                cell.Notes,

                LocalizationService.Get("Notes"),

                MessageBoxButton.OK,

                MessageBoxImage.Information);
        }

        private DataGridTemplateColumn CreateCalendarDateColumn(
    DateTime date,
    int dayIndex)
        {
            DataGridTemplateColumn column =
                new()
                {
                    Width = new DataGridLength(85),

                    Header =
                        CreateCalendarDateHeader(date)
                };


            DataTemplate template =
                new();


            FrameworkElementFactory border =
                new(typeof(Border));


            border.SetBinding(
                Border.BackgroundProperty,
                new Binding(
                    $"Days[{dayIndex}].Background"));


            border.SetValue(
                Border.PaddingProperty,
                new Thickness(4));


            FrameworkElementFactory text =
                new(typeof(TextBlock));

            border.SetBinding(
                FrameworkElement.TagProperty,
                new Binding($"Days[{dayIndex}]"));

            border.AddHandler(
                UIElement.PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler(CalendarNoteCell_Click),
                true);

            text.SetBinding(
                TextBlock.TextProperty,
                new Binding(
                    $"Days[{dayIndex}].Text"));


            text.SetBinding(
                TextBlock.ForegroundProperty,
                new Binding(
                    $"Days[{dayIndex}].Foreground"));


            text.SetBinding(
                TextBlock.ToolTipProperty,
                new Binding(
                    $"Days[{dayIndex}].ToolTip"));


            text.SetValue(
                TextBlock.HorizontalAlignmentProperty,
                HorizontalAlignment.Center);


            text.SetValue(
                TextBlock.VerticalAlignmentProperty,
                VerticalAlignment.Center);


            text.SetValue(
                TextBlock.FontWeightProperty,
                FontWeights.SemiBold);


            border.AppendChild(text);

            template.VisualTree =
                border;

            column.CellTemplate =
                template;


            return column;
        }

        private object CreateCalendarDateHeader(
    DateTime date)
        {
            StackPanel panel =
                new()
                {
                    HorizontalAlignment =
                        HorizontalAlignment.Center
                };


            panel.Children.Add(
                new TextBlock
                {
                    Text =
                        date.ToString(
                            "ddd",
                            CultureInfo.CurrentCulture),

                    HorizontalAlignment =
                        HorizontalAlignment.Center,

                    FontWeight =
                        FontWeights.SemiBold
                });


            panel.Children.Add(
                new TextBlock
                {
                    Text =
                        date.ToString(
                            "dd MMM",
                            CultureInfo.CurrentCulture),

                    HorizontalAlignment =
                        HorizontalAlignment.Center
                });


            return panel;
        }

        // ================================================================
        // CALENDAR ROW
        // ================================================================

        public class EmployeeCalendarRow
        {
            public string DisplayName { get; set; } = "";

            public string Department { get; set; } = "";

            public ObservableCollection<CalendarDay> Days { get; }
                = new();
        }

        // ================================================================
        // CALENDAR DAY
        // ================================================================

        public class CalendarDay : INotifyPropertyChanged
        {
            private string _status = "";

            public DateTime Date { get; set; }

            public bool IsWeekend { get; set; }

            public string Status
            {
                get => _status;

                set
                {
                    _status = value;

                    OnPropertyChanged(nameof(Status));
                    OnPropertyChanged(nameof(Background));
                }
            }

            public Brush Background
            {
                get
                {
                    if (IsWeekend)
                    {
                        return new SolidColorBrush(
                            Color.FromRgb(210, 210, 210));
                    }

                    return Status switch
                    {
                        "OFFICE" =>
                            new SolidColorBrush(
                                Color.FromRgb(219, 234, 254)),

                        "HOME" =>
                            new SolidColorBrush(
                                Color.FromRgb(187, 247, 208)),

                        "ABSENT" =>
                            new SolidColorBrush(
                                Color.FromRgb(254, 202, 202)),

                        "HOLIDAY" =>
                            new SolidColorBrush(
                                Color.FromRgb(254, 240, 138)),

                        _ => Brushes.White
                    };
                }
            }

            public event PropertyChangedEventHandler? PropertyChanged;

            private void OnPropertyChanged(string propertyName)
            {
                PropertyChanged?.Invoke(
                    this,
                    new PropertyChangedEventArgs(propertyName));
            }
        }
    }
}