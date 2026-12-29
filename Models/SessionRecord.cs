using System;

namespace FlowDesk.Models;

public sealed class SessionRecord
{
    public string TaskName { get; set; } = "";
    public int PlannedMinutes { get; set; }
    public int ActualMinutes { get; set; }
    public DateTime CompletedAt { get; set; }

    // Added later: records written by older versions simply leave these unset.
    public DateTime? StartedAt { get; set; }
    public bool StoppedEarly { get; set; }
}
