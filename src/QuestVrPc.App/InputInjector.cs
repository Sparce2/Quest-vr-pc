using System.Runtime.InteropServices;
using QuestVrPc.Core;

namespace QuestVrPc.App;

/// <summary>Mouse e teclado via SendInput (teclas por scan code, que os jogos enxergam).</summary>
public static class InputInjector
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public int MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    private const uint TypeMouse = 0, TypeKeyboard = 1;
    private const uint MouseMoveFlag = 0x0001, LeftDown = 0x0002, LeftUp = 0x0004,
        RightDown = 0x0008, RightUp = 0x0010, Wheel = 0x0800;
    private const uint KeyUp = 0x0002, ScanCode = 0x0008;

    public static void Move(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return;
        Mouse(new MouseInput { Dx = dx, Dy = dy, Flags = MouseMoveFlag });
    }

    public static void Apply(IEnumerable<PadAction> actions)
    {
        foreach (var (output, down) in actions)
        {
            switch (output)
            {
                case PadOutput.MouseLeft: Mouse(new MouseInput { Flags = down ? LeftDown : LeftUp }); break;
                case PadOutput.MouseRight: Mouse(new MouseInput { Flags = down ? RightDown : RightUp }); break;
                case PadOutput.WheelUp: if (down) Mouse(new MouseInput { Flags = Wheel, MouseData = 120 }); break;
                case PadOutput.WheelDown: if (down) Mouse(new MouseInput { Flags = Wheel, MouseData = -120 }); break;
                default: Key(Scan(output), down); break;
            }
        }
    }

    private static ushort Scan(PadOutput output) => output switch
    {
        PadOutput.W => 0x11, PadOutput.A => 0x1E, PadOutput.S => 0x1F, PadOutput.D => 0x20,
        PadOutput.Space => 0x39, PadOutput.Shift => 0x2A, PadOutput.Ctrl => 0x1D,
        PadOutput.R => 0x13, PadOutput.E => 0x12, PadOutput.F => 0x21,
        PadOutput.Escape => 0x01, PadOutput.Tab => 0x0F,
        PadOutput.D1 => 0x02, PadOutput.D2 => 0x03, PadOutput.D3 => 0x04, PadOutput.D4 => 0x05,
        _ => 0,
    };

    private static void Mouse(MouseInput mouse)
        => Send(new Input { Type = TypeMouse, Data = new InputUnion { Mouse = mouse } });

    private static void Key(ushort scan, bool down)
        => Send(new Input
        {
            Type = TypeKeyboard,
            Data = new InputUnion { Keyboard = new KeyboardInput { Scan = scan, Flags = ScanCode | (down ? 0 : KeyUp) } },
        });

    private static void Send(Input input) => SendInput(1, new[] { input }, Marshal.SizeOf<Input>());
}
