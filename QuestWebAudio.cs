using System.IO;
using System.Net.Http;
using NAudio.Wave;

namespace StreamQuest;

internal static class QuestWebAudio
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    internal static async Task<int> PlayAsync()
    {
        try
        {
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = Timeout };
            using var response = await client.GetAsync(
                "http://127.0.0.1:27184/audio.pcm", HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync();

            var format = new WaveFormat(48_000, 16, 2);
            var provider = new BufferedWaveProvider(format)
            {
                BufferDuration = TimeSpan.FromMilliseconds(280),
                DiscardOnBufferOverflow = true
            };
            using var player = new WaveOutEvent { DesiredLatency = 120 };
            player.Init(provider);

            var buffer = new byte[8192];
            int remaining = 0;
            bool started = false;
            while (!started || player.PlaybackState == PlaybackState.Playing)
            {
                int bytes = await stream.ReadAsync(buffer.AsMemory(remaining)).AsTask().WaitAsync(Timeout);
                if (bytes == 0) break;

                int total = remaining + bytes;
                int aligned = total - total % format.BlockAlign;
                provider.AddSamples(buffer, 0, aligned);
                remaining = total - aligned;
                Buffer.BlockCopy(buffer, aligned, buffer, 0, remaining);
                if (!started && provider.BufferedDuration >= TimeSpan.FromMilliseconds(100))
                {
                    player.Play();
                    started = true;
                }
            }

            return 0;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or TimeoutException
            or OperationCanceledException or NAudio.MmException)
        {
            return 1;
        }
    }
}
