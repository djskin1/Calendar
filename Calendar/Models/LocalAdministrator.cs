namespace Calendar.Models
{
    public class LocalAdministrator
    {
        public int Id { get; set; }

        public string Username { get; set; } = "";

        public string DisplayName { get; set; } = "";

        public string PasswordHash { get; set; } = "";

        public string PasswordSalt { get; set; } = "";

        public int PasswordIterations { get; set; }

        public bool IsEnabled { get; set; } = true;

        public string LanguageCode { get; set; } = "en";

        public string Theme { get; set; } = "System";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? LastLoginAt { get; set; }

        public ICollection<LocalAdministratorRole> LocalAdministratorRoles { get; set; }
            = new List<LocalAdministratorRole>();
    }
}