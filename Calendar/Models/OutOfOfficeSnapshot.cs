namespace Calendar.Models
{
    public class OutOfOfficeSnapshot
    {
        public int UserId { get; set; }

        public User? User { get; set; }

        public bool IsAlwaysEnabled { get; set; }

        public DateTime? StartUtc { get; set; }

        public DateTime? EndUtc { get; set; }

        public string? Notes { get; set; }

        public DateTime LastCheckedUtc { get; set; }
    }
}