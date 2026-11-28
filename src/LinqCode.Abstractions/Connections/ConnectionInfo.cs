namespace LinqCode.Abstractions.Connections;

public sealed class ConnectionInfo : IConnectionInfo
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public string DriverId { get; set; } = string.Empty;

    public string DriverVersion { get; set; } = "1.0";

    public string? ConnectionString { get; set; }

    public string? PasswordRef { get; set; }

    public string? AttachFile { get; set; }

    public IDictionary<string, string> DriverData { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public IList<string> Tags { get; } = [];

    public DateTimeOffset? LastUsedAt { get; set; }

    public ConnectionInfo Clone()
    {
        var clone = new ConnectionInfo
        {
            Id = Id,
            Name = Name,
            DriverId = DriverId,
            DriverVersion = DriverVersion,
            ConnectionString = ConnectionString,
            PasswordRef = PasswordRef,
            AttachFile = AttachFile,
            LastUsedAt = LastUsedAt,
        };

        foreach (var pair in DriverData)
        {
            clone.DriverData[pair.Key] = pair.Value;
        }

        foreach (var tag in Tags)
        {
            clone.Tags.Add(tag);
        }

        return clone;
    }
}
