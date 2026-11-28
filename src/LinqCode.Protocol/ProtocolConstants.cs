namespace LinqCode.Protocol;

public static class ProtocolConstants
{
    public const int CurrentVersion = 1;

    public const string PipePrefix = "lp-host-";

    public const string QueryIdHeader = "lp.query.id";

    public const int MaxRedirects = 3;
}
