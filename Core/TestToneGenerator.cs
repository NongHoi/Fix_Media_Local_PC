using System;
using System.IO;
using System.Media;

namespace AudioBoostOne.Core;

/// <summary>
/// Generates a clean short stereo WAV chime in memory to test output loudness before/after adjustments.
/// </summary>
public static class TestToneGenerator
{
    public static void PlayTestChime(float amplitude = 0.25f)
    {
        const int sampleRate = 48000;
        const int channels = 2;
        const float durationSec = 1.15f;
        int totalFrames = (int)(sampleRate * durationSec);
        int dataBytes = totalFrames * channels * 2; // 16-bit PCM

        using var ms = new MemoryStream(44 + dataBytes);
        using var bw = new BinaryWriter(ms);

        // RIFF WAV header
        bw.Write("RIFF"u8);
        bw.Write(36 + dataBytes);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)channels);
        bw.Write(sampleRate);
        bw.Write(sampleRate * channels * 2);
        bw.Write((short)(channels * 2));
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(dataBytes);

        // Two warm chord chimes (A4 + E5, then C#5 + A5) with smooth envelope
        for (int i = 0; i < totalFrames; i++)
        {
            float t = (float)i / sampleRate;
            float env;
            float sig;
            if (t < 0.55f)
            {
                float lt = t / 0.55f;
                env = MathF.Sin(MathF.PI * MathF.Min(lt, 1f)) * (1f - lt * 0.35f);
                sig = 0.55f * MathF.Sin(2f * MathF.PI * 440f * t) +
                      0.35f * MathF.Sin(2f * MathF.PI * 659.25f * t) +
                      0.10f * MathF.Sin(2f * MathF.PI * 880f * t);
            }
            else
            {
                float lt = (t - 0.55f) / 0.60f;
                env = MathF.Sin(MathF.PI * MathF.Min(lt, 1f)) * (1f - lt * 0.25f);
                sig = 0.50f * MathF.Sin(2f * MathF.PI * 554.37f * t) +
                      0.40f * MathF.Sin(2f * MathF.PI * 880f * t) +
                      0.10f * MathF.Sin(2f * MathF.PI * 1108.73f * t);
            }

            short sample = (short)Math.Clamp(sig * env * amplitude * 32767f, -32767f, 32767f);
            bw.Write(sample);
            bw.Write(sample);
        }

        ms.Position = 0;
        using var player = new SoundPlayer(ms);
        player.Play();
    }
}

