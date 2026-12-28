using System.Runtime.InteropServices;

namespace QuestVrPc.App;

/// <summary>Move o mouse de forma relativa via SendInput (funciona em jogos).</summary>
public static class MouseInjector
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    private const uint InputMouse = 0;
    private const uint MouseMove = 0x0001;

    public static void Move(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return;
        var inputs = new[]
        {
            new Input
            {
                Type = InputMouse,
                Mouse = new MouseInput { Dx = dx, Dy = dy, Flags = MouseMove },
            },
        };
        SendInput(1, inputs, Marshal.SizeOf<Input>());
    }
}
