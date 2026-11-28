using System.Collections.ObjectModel;
using System.Xml.Linq;

namespace LinqCode.Core.Queries;

/// <summary>.linq 头部连接引用。密码永不写入此结构。</summary>
public sealed class ConnectionHeader
{
    public string? Id { get; set; }

    public bool Persist { get; set; }

    public string? DriverName { get; set; }

    public string? DriverAssembly { get; set; }

    public string? DriverPublicKeyToken { get; set; }

    public string? AttachFileName { get; set; }

    public string? DisplayName { get; set; }

    public Dictionary<string, string> DriverData { get; } = new(StringComparer.Ordinal);

    public List<XElement> UnknownElements { get; } = new();

    public bool IsEmpty =>
        Id is null
        && DriverName is null
        && AttachFileName is null
        && DisplayName is null
        && DriverData.Count == 0
        && UnknownElements.Count == 0;

    internal static ConnectionHeader Read(XElement element)
    {
        var connection = new ConnectionHeader
        {
            Id = ReadValue(element, "ID"),
            Persist = ReadBool(element, "Persist"),
            AttachFileName = ReadValue(element, "AttachFileName"),
            DisplayName = ReadValue(element, "DisplayName"),
        };

        var driver = element.Element("Driver");
        if (driver is not null)
        {
            connection.DriverName = driver.Value.Trim();
            connection.DriverAssembly = driver.Attribute("Assembly")?.Value;
            connection.DriverPublicKeyToken = driver.Attribute("PublicKeyToken")?.Value;
        }

        var driverData = element.Element("DriverData");
        if (driverData is not null)
        {
            foreach (var item in driverData.Elements())
            {
                connection.DriverData[item.Name.LocalName] = item.Value;
            }
        }

        foreach (var child in element.Elements())
        {
            if (child.Name.LocalName is "ID" or "Persist" or "Driver" or "AttachFileName" or "DisplayName" or "DriverData")
            {
                continue;
            }

            connection.UnknownElements.Add(new XElement(child));
        }

        return connection;
    }

    internal XElement Write()
    {
        var element = new XElement("Connection");
        if (Id is not null)
        {
            element.Add(new XElement("ID", Id));
        }

        if (Persist)
        {
            element.Add(new XElement("Persist", "true"));
        }

        if (DriverName is not null)
        {
            var driver = new XElement("Driver", DriverName);
            if (DriverAssembly is not null)
            {
                driver.Add(new XAttribute("Assembly", DriverAssembly));
            }

            if (DriverPublicKeyToken is not null)
            {
                driver.Add(new XAttribute("PublicKeyToken", DriverPublicKeyToken));
            }

            element.Add(driver);
        }

        if (AttachFileName is not null)
        {
            element.Add(new XElement("AttachFileName", AttachFileName));
        }

        if (DisplayName is not null)
        {
            element.Add(new XElement("DisplayName", DisplayName));
        }

        if (DriverData.Count > 0)
        {
            var data = new XElement("DriverData");
            foreach (var (key, value) in DriverData)
            {
                data.Add(new XElement(XName.Get(key), value));
            }

            element.Add(data);
        }

        foreach (var unknown in UnknownElements)
        {
            element.Add(new XElement(unknown));
        }

        return element;
    }

    private static string? ReadValue(XElement parent, string name) => parent.Element(name)?.Value.Trim();

    private static bool ReadBool(XElement parent, string name)
    {
        var value = ReadValue(parent, name);
        return bool.TryParse(value, out var result) && result;
    }
}
