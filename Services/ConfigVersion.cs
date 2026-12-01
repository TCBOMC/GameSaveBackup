using System.Threading;

namespace GameSaveBackup.Services;

public sealed class ConfigVersion
{
    private int _value;

    public int Value => Volatile.Read(ref _value);

    public int Bump() => Interlocked.Increment(ref _value);
}
