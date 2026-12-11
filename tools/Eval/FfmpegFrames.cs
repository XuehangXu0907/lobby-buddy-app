using System.Diagnostics;

namespace LobbyBuddy.Eval;

/// <summary>Streams decoded 1920x1080 BGRA frames from a recording through ffmpeg.</summary>
public static class FfmpegFrames
{
    public const int Width = 1920;
    public const int Height = 1080;

    /// <summary>Frame i has time start + i / fps. The same buffer is reused between iterations.</summary>
    public static IEnumerable<byte[]> Read(string recording, double start, double duration, int fps = 10)
    {
        var psi = new ProcessStartInfo("ffmpeg")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in new[]
        {
            "-v", "error", "-ss", start.ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
            "-t", duration.ToString("F3", System.Globalization.CultureInfo.InvariantCulture), "-i", recording,
            "-an", "-vf", $"fps={fps}", "-f", "rawvideo", "-pix_fmt", "bgra", "-",
        }) psi.ArgumentList.Add(a);
        using var process = Process.Start(psi)!;
        process.ErrorDataReceived += static (_, _) => { };
        _ = process.StandardError.ReadToEndAsync();
        var buffer = new byte[Width * Height * 4];
        var stream = process.StandardOutput.BaseStream;
        try
        {
            while (true)
            {
                var got = 0;
                while (got < buffer.Length)
                {
                    var n = stream.Read(buffer, got, buffer.Length - got);
                    if (n == 0) break;
                    got += n;
                }
                if (got < buffer.Length) yield break;
                yield return buffer;
            }
        }
        finally
        {
            if (!process.HasExited) process.Kill();
        }
    }
}
