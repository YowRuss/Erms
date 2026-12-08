using System.ComponentModel.DataAnnotations;

namespace Erms.Models.Entities;

/// <summary>Table: AnnouncementTypes.</summary>
public class AnnouncementType
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = string.Empty;

    /// <summary>Tailwind colour family for the badge (e.g. "blue").</summary>
    [MaxLength(20)] public string Color { get; set; } = "slate";
}

/// <summary>Table: Announcements.</summary>
public class Announcement : IHasTimestamps
{
    public int Id { get; set; }
    public int AnnouncementTypeId { get; set; }
    public AnnouncementType? AnnouncementType { get; set; }

    [MaxLength(255)] public string Title { get; set; } = string.Empty;

    /// <summary>Sanitised rich-text HTML.</summary>
    public string Body { get; set; } = string.Empty;

    public bool IsPinned { get; set; }
    public bool RequiresAcknowledgment { get; set; }

    /// <summary>"All", "Teaching" or "Non-Teaching".</summary>
    [MaxLength(20)] public string Audience { get; set; } = "All";

    public DateTime PublishAt { get; set; }
    public DateTime? ExpiresAt { get; set; }

    /// <summary>Set when auto-posted for an event adviser assignment.</summary>
    public int? EventId { get; set; }
    public Event? Event { get; set; }

    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Table: AnnouncementAcknowledgments.</summary>
public class AnnouncementAcknowledgment : IUserOwned
{
    public int Id { get; set; }
    public int AnnouncementId { get; set; }
    public Announcement? Announcement { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public DateTime AcknowledgedAt { get; set; }
}

/// <summary>Table: EventTypes.</summary>
public class EventType
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = string.Empty;
    [MaxLength(20)] public string Color { get; set; } = "slate";
}

/// <summary>Table: Events.</summary>
public class Event : IHasTimestamps
{
    public int Id { get; set; }
    public int EventTypeId { get; set; }
    public EventType? EventType { get; set; }

    [MaxLength(255)] public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    [MaxLength(255)] public string? Venue { get; set; }

    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    public DateTime? RegistrationDeadline { get; set; }

    /// <summary>NULL = unlimited.</summary>
    public int? Capacity { get; set; }

    public int? AdviserId { get; set; }
    public User? Adviser { get; set; }

    /// <summary>Scheduled, Cancelled, Completed.</summary>
    [MaxLength(20)] public string Status { get; set; } = "Scheduled";

    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Table: EventAttendees.</summary>
public class EventAttendee : IUserOwned
{
    public int Id { get; set; }
    public int EventId { get; set; }
    public Event? Event { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public DateTime RegisteredAt { get; set; }
    public bool Attended { get; set; }
    public DateTime? AttendedAt { get; set; }
}

/// <summary>Table: HrMessages. Private 1-on-1 thread per employee (EmployeeId) with HR.</summary>
public class HrMessage
{
    public long Id { get; set; }

    /// <summary>The employee who owns the thread.</summary>
    public int EmployeeId { get; set; }
    public User? Employee { get; set; }

    /// <summary>Employee or HR user who wrote the message.</summary>
    public int SenderId { get; set; }
    public User? Sender { get; set; }

    public string? Message { get; set; }
    [MaxLength(500)] public string? AttachmentPath { get; set; }

    /// <summary>image, document or voice. One media type per message.</summary>
    [MaxLength(20)] public string? AttachmentType { get; set; }

    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
}
