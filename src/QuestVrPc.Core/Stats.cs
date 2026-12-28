namespace QuestVrPc.Core;

/// <summary>Estatisticas simples e seguras entre threads para a interface.</summary>
public sealed class StreamStats
{
    private long _framesSent;
    private long _bytesSent;
    private long _posesReceived;
    private long _lastPingMs = -1;
    private readonly Queue<long> _frameTimes = new();
    private readonly object _lock = new();

    public void RecordFrame(int bytes, long nowMs)
    {
        Interlocked.Increment(ref _framesSent);
        Interlocked.Add(ref _bytesSent, bytes);
        lock (_lock)
        {
            _frameTimes.Enqueue(nowMs);
            while (_frameTimes.Count > 0 && nowMs - _frameTimes.Peek() > 2000) _frameTimes.Dequeue();
        }
    }

    public void RecordPose() => Interlocked.Increment(ref _posesReceived);
    public void RecordPing(long rttMs) => Interlocked.Exchange(ref _lastPingMs, rttMs);

    public long FramesSent => Interlocked.Read(ref _framesSent);
    public long BytesSent => Interlocked.Read(ref _bytesSent);
    public long PosesReceived => Interlocked.Read(ref _posesReceived);
    public long LastPingMs => Interlocked.Read(ref _lastPingMs);

    public double FramesPerSecond(long nowMs)
    {
        lock (_lock)
        {
            while (_frameTimes.Count > 0 && nowMs - _frameTimes.Peek() > 2000) _frameTimes.Dequeue();
            return _frameTimes.Count / 2.0;
        }
    }
}
