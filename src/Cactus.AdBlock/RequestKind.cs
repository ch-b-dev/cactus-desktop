namespace Cactus.AdBlock;

/// <summary>What a request is for. A rule can apply to several kinds.</summary>
[Flags]
public enum RequestKind
{
    None = 0,
    Script = 1,
    Image = 2,
    Stylesheet = 4,
    Frame = 8,
    Fetch = 16,
    Media = 32,
    Font = 64,
    WebSocket = 128,
    Ping = 256,
    Object = 512,
    Other = 1024,

    /// <summary>Everything a page loads. A new window is something else, so it isn't part of this.</summary>
    All = 2047,
    Popup = 2048
}
