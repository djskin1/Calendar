namespace Calendar.Models
{
    public class CalendarGroupMember
    {
        public int CalendarGroupId { get; set; }

        public CalendarGroup? CalendarGroup { get; set; }

        public int UserId { get; set; }

        public User? User { get; set; }
    }
}