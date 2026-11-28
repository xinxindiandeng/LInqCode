namespace LinqCode.Abstractions.Connections;

/// <summary>连接定义。密码只保存引用，真实值由平台密码库托管。</summary>
public interface IConnectionInfo
{
    Guid Id { get; }

    string Name { get; set; }

    string DriverId { get; set; }

    string DriverVersion { get; set; }

    string? ConnectionString { get; set; }

    /// <summary>形如 <c>secret://conn/&lt;id&gt;</c>；磁盘上不得出现明文密码。</summary>
    string? PasswordRef { get; set; }

    string? AttachFile { get; set; }

    IDictionary<string, string> DriverData { get; }

    IList<string> Tags { get; }

    DateTimeOffset? LastUsedAt { get; set; }
}
