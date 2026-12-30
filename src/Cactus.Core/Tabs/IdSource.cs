namespace Cactus.Core.Tabs;

/// <summary>Gives every window, tab and group its own number, also after a restart.</summary>
public sealed class IdSource(long last = 0)
{
    private long last = last;

    public long Next() => Interlocked.Increment(ref last);
}
