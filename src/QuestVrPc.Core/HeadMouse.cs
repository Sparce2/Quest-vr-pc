namespace QuestVrPc.Core;

/// <summary>
/// Converte o movimento da cabeca (yaw/pitch em graus) em movimento
/// relativo do mouse. A primeira pose vira a referencia (centro);
/// recentralizar redefine a referencia sem mover o mouse.
/// </summary>
public sealed class HeadMouseConverter
{
    public double SensitivityPxPerDegree { get; set; } = 12.0;
    public double DeadZoneDegrees { get; set; } = 0.04;
    public double Smoothing { get; set; } = 0.35; // 0 = sem suavizar, perto de 1 = muito suave
    public int MaxPixelsPerUpdate { get; set; } = 220;
    public bool InvertYaw { get; set; }
    public bool InvertPitch { get; set; }
    public bool Enabled { get; set; } = true;

    private double? _lastYaw;
    private double? _lastPitch;
    private double _smoothX;
    private double _smoothY;
    private double _carryX; // resto fracionario, para nao perder movimento lento
    private double _carryY;

    public void Recenter()
    {
        _lastYaw = null;
        _lastPitch = null;
        _smoothX = _smoothY = _carryX = _carryY = 0;
    }

    /// <summary>Menor diferenca angular entre dois angulos, em (-180, 180].</summary>
    public static double AngleDelta(double fromDeg, double toDeg)
    {
        var delta = (toDeg - fromDeg) % 360.0;
        if (delta > 180) delta -= 360;
        if (delta <= -180) delta += 360;
        return delta;
    }

    public (int Dx, int Dy) Update(double yawDeg, double pitchDeg)
    {
        if (_lastYaw is null || _lastPitch is null)
        {
            _lastYaw = yawDeg;
            _lastPitch = pitchDeg;
            return (0, 0);
        }

        var dYaw = AngleDelta(_lastYaw.Value, yawDeg);
        var dPitch = AngleDelta(_lastPitch.Value, pitchDeg);
        _lastYaw = yawDeg;
        _lastPitch = pitchDeg;

        if (!Enabled) return (0, 0);
        if (Math.Abs(dYaw) < DeadZoneDegrees) dYaw = 0;
        if (Math.Abs(dPitch) < DeadZoneDegrees) dPitch = 0;

        // Virar a cabeca para a direita (yaw sobe) move o mouse para a
        // direita; olhar para cima (pitch sobe) move o mouse para cima.
        var targetX = dYaw * SensitivityPxPerDegree * (InvertYaw ? -1 : 1);
        var targetY = -dPitch * SensitivityPxPerDegree * (InvertPitch ? -1 : 1);

        var keep = Math.Clamp(Smoothing, 0, 0.95);
        _smoothX = _smoothX * keep + targetX * (1 - keep);
        _smoothY = _smoothY * keep + targetY * (1 - keep);

        _carryX += Math.Clamp(_smoothX, -MaxPixelsPerUpdate, MaxPixelsPerUpdate);
        _carryY += Math.Clamp(_smoothY, -MaxPixelsPerUpdate, MaxPixelsPerUpdate);
        var dx = (int)Math.Truncate(_carryX);
        var dy = (int)Math.Truncate(_carryY);
        _carryX -= dx;
        _carryY -= dy;
        return (dx, dy);
    }
}
