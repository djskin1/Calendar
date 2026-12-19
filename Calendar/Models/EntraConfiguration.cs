using System;
using System.Collections.Generic;
using System.Text;

namespace Calendar.Models
{
    public class EntraConfiguration
    {
        public int Id { get; set; }

        public bool IsEnabled { get; set; }

        // Single Sign-On configuration

        public bool SsoEnabled { get; set; }
        public bool SsoDomainJoinedEnabled { get; set; }
        public bool SsoEntraJoinedEnabled { get; set; }
        public bool SsoHybridJoinedEnabled { get; set; }

        //azure connection

        public string TenantId { get; set; } = "";
        public string ClientId { get; set; } = "";

        public DateTime? LastGroupSyncAt { get; set; }

        // Out of Office synchronization

        public bool OooSyncEnabled { get; set; }

        public int OooSyncIntervalMinutes { get; set; } = 5;

        public bool OooImportNotes { get; set; }

        public DateTime? OooSyncRequestedUtc { get; set; }

        public DateTime? LastOooAttemptUtc { get; set; }

        public DateTime? LastOooSuccessUtc { get; set; }

        public int? LastOooResult { get; set; }

        public DateTime ModifiedAt { get; set; } = DateTime.UtcNow;
    }
}
