namespace QuestVrPc.Core;

/// <summary>Estado do controle ligado no celular. Eixos de -1 a 1; gatilhos de 0 a 1.</summary>
public sealed record GamepadState(
    double Lx = 0, double Ly = 0, double Rx = 0, double Ry = 0,
    double Lt = 0, double Rt = 0, int Buttons = 0);

/// <summary>Botões no campo <see cref="GamepadState.Buttons"/> (bitmask).</summary>
public static class PadButtons
{
    public const int Cross = 1, Circle = 2, Square = 4, Triangle = 8, L1 = 16, R1 = 32, Share = 64,
        Options = 128, L3 = 256, R3 = 512, Up = 1024, Down = 2048, Left = 4096, Right = 8192;
}

/// <summary>Teclas e botões de mouse que o controle pode segurar no PC.</summary>
public enum PadOutput
{
    W, A, S, D, Space, Shift, Ctrl, R, E, F, Escape, Tab, D1, D2, D3, D4,
    MouseLeft, MouseRight, WheelUp, WheelDown,
}

public readonly record struct PadAction(PadOutput Output, bool Down);

/// <summary>
/// Traduz o controle em teclado e mouse (mapa no estilo Minecraft/FPS).
/// Só devolve o que mudou, e <see cref="ReleaseAll"/> garante que nenhuma
/// tecla fica presa quando a conexão cai.
/// </summary>
public sealed class GamepadMapper
{
    public const double MoveThreshold = 0.4;
    public const double TriggerThreshold = 0.35;
    public const double LookDeadZone = 0.15;
    public double LookPixelsPerSecond { get; set; } = 1100;

    private readonly HashSet<PadOutput> _held = new();
    private GamepadState _state = new();
    private double _carryX, _carryY;

    public bool AnyHeld => _held.Count > 0;

    public IReadOnlyList<PadAction> Update(GamepadState state)
    {
        _state = state;
        var wanted = Wanted(state);
        var actions = new List<PadAction>();
        foreach (var output in _held.Where(o => !wanted.Contains(o)).ToList())
        {
            _held.Remove(output);
            actions.Add(new PadAction(output, false));
        }
        foreach (var output in wanted)
            if (_held.Add(output)) actions.Add(new PadAction(output, true));
        return actions;
    }

    public IReadOnlyList<PadAction> ReleaseAll() => Update(new GamepadState());

    /// <summary>Movimento do mouse pelo analógico direito durante <paramref name="seconds"/>.</summary>
    public (int Dx, int Dy) Look(double seconds)
    {
        var dt = Math.Clamp(seconds, 0, 0.05); // atraso da rede não vira um giro enorme
        _carryX += Curve(_state.Rx) * LookPixelsPerSecond * dt;
        _carryY += Curve(_state.Ry) * LookPixelsPerSecond * dt;
        var dx = (int)Math.Truncate(_carryX);
        var dy = (int)Math.Truncate(_carryY);
        _carryX -= dx;
        _carryY -= dy;
        return (dx, dy);
    }

    private static double Curve(double v)
    {
        var magnitude = Math.Min(Math.Abs(v), 1);
        if (!(magnitude > LookDeadZone)) return 0;
        var t = (magnitude - LookDeadZone) / (1 - LookDeadZone);
        return Math.Sign(v) * t * t; // fino no centro, rápido na ponta
    }

    private static HashSet<PadOutput> Wanted(GamepadState s)
    {
        var w = new HashSet<PadOutput>();
        if (s.Ly < -MoveThreshold) w.Add(PadOutput.W);
        if (s.Ly > MoveThreshold) w.Add(PadOutput.S);
        if (s.Lx < -MoveThreshold) w.Add(PadOutput.A);
        if (s.Lx > MoveThreshold) w.Add(PadOutput.D);
        if (s.Rt > TriggerThreshold) w.Add(PadOutput.MouseLeft);
        if (s.Lt > TriggerThreshold) w.Add(PadOutput.MouseRight);
        void Map(int button, PadOutput output) { if ((s.Buttons & button) != 0) w.Add(output); }
        Map(PadButtons.Cross, PadOutput.Space);
        Map(PadButtons.Circle, PadOutput.Shift);
        Map(PadButtons.Square, PadOutput.R);
        Map(PadButtons.Triangle, PadOutput.E);
        Map(PadButtons.L1, PadOutput.WheelUp);
        Map(PadButtons.R1, PadOutput.WheelDown);
        Map(PadButtons.L3, PadOutput.Ctrl);
        Map(PadButtons.R3, PadOutput.F);
        Map(PadButtons.Options, PadOutput.Escape);
        Map(PadButtons.Share, PadOutput.Tab);
        Map(PadButtons.Up, PadOutput.D1);
        Map(PadButtons.Left, PadOutput.D2);
        Map(PadButtons.Right, PadOutput.D3);
        Map(PadButtons.Down, PadOutput.D4);
        return w;
    }
}
