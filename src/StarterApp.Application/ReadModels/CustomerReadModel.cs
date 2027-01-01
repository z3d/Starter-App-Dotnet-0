namespace StarterApp.Application.ReadModels;

public class CustomerReadModel
{
    public int Id { get; set; }
    // Sent back with a correction, so that one made from an older page changes nothing (SeenVersion).
    public string Version { get; set; } = string.Empty;
    public DateTimeOffset ChangedAt { get; set; }
    public bool ChangedByMe { get; set; }

    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public DateTimeOffset DateCreated { get; set; }
    public bool IsActive { get; set; }
}



