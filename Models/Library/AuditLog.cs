using System;
using System.Collections.Generic;

namespace Library_Management_System.Models.Library;

public partial class AuditLog
{
    public long AuditLogId { get; set; }

    public string? ActorUserId { get; set; }

    public string ActorNameSnapshot { get; set; } = null!;

    public string ActionType { get; set; } = null!;

    public string EntityName { get; set; } = null!;

    public string AffectedRecordId { get; set; } = null!;

    public DateTime OccurredAtUtc { get; set; }

    public string? DetailsJson { get; set; }
}
