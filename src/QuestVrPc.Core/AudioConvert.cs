using System.Buffers.Binary;

namespace QuestVrPc.Core;

/// <summary>Converte o som capturado do Windows para PCM 16 bits estéreo.</summary>
public static class AudioConvert
{
    /// <param name="input">Amostras intercaladas: float 32 bits, ou PCM 16 bits.</param>
    public static byte[] ToPcm16Stereo(ReadOnlySpan<byte> input, int channels, bool isFloat)
    {
        if (channels < 1) return Array.Empty<byte>();
        var sampleSize = isFloat ? 4 : 2;
        var frameSize = sampleSize * channels;
        var frames = input.Length / frameSize;
        var output = new byte[frames * 4];
        for (var i = 0; i < frames; i++)
        {
            var frame = input.Slice(i * frameSize, frameSize);
            for (var c = 0; c < 2; c++)
            {
                // Mono é repetido nos dois lados; 5.1/7.1 usa frente esquerda e direita.
                var sample = frame.Slice(Math.Min(c, channels - 1) * sampleSize, sampleSize);
                short value = isFloat
                    ? (short)(Math.Clamp(BinaryPrimitives.ReadSingleLittleEndian(sample), -1f, 1f) * 32767f)
                    : BinaryPrimitives.ReadInt16LittleEndian(sample);
                BinaryPrimitives.WriteInt16LittleEndian(output.AsSpan(i * 4 + c * 2, 2), value);
            }
        }
        return output;
    }
}
