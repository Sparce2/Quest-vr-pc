namespace QuestVrPc.Core;

/// <summary>Estatisticas simples e seguras entre threads para a interface.</summary>
public sealed class StreamStats
{
    private long _framesSent;
    private long _bytesSent;
    private long _posesReceived;
    private long _lastPingMs = -1;
    private readonly Queue<long> _frameTimes = new();
    private readonly Queue<(long At, int Bytes)> _byteWindow = new();
    private long _framesDropped;
    private readonly object _lock = new();

    public void RecordFrame(int bytes, long nowMs)
    {
        Interlocked.Increment(ref _framesSent);
        Interlocked.Add(ref _bytesSent, bytes);
        lock (_lock)
        {
            _frameTimes.Enqueue(nowMs);
            _byteWindow.Enqueue((nowMs, bytes));
            while (_frameTimes.Count > 0 && nowMs - _frameTimes.Peek() > 2000) _frameTimes.Dequeue();
            while (_byteWindow.Count > 0 && nowMs - _byteWindow.Peek().At > 2000) _byteWindow.Dequeue();
        }
    }

    /// <summary>Zera tudo (chamado a cada nova conexão).</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _frameTimes.Clear();
            _byteWindow.Clear();
            _framesSent = _bytesSent = _posesReceived = _framesDropped = 0;
            _lastPingMs = -1;
        }
    }

    public void RecordPose() => Interlocked.Increment(ref _posesReceived);
    public void RecordDropped() => Interlocked.Increment(ref _framesDropped);
    public long FramesDropped => Interlocked.Read(ref _framesDropped);

    /// <summary>Taxa de envio recente, em megabits por segundo.</summary>
    public double MegabitsPerSecond(long nowMs)
    {
        lock (_lock)
        {
            while (_byteWindow.Count > 0 && nowMs - _byteWindow.Peek().At > 2000) _byteWindow.Dequeue();
            return _byteWindow.Sum(f => (long)f.Bytes) * 8.0 / 2.0 / 1_000_000.0;
        }
    }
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
