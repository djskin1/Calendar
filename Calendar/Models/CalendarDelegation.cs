namespace Calendar.Models
{
    public class CalendarDelegation
    {
        public int OwnerUserId { get; set; }

        public User? OwnerUser { get; set; }

        public int DelegateUserId { get; set; }

        public User? DelegateUser { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}