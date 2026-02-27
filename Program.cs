using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NAudio.CoreAudioApi;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;

class Program
{
    // Tracks the original volume of media apps (Spotify, Chrome) so we can restore them accurately
    static Dictionary<int, float> originalMediaVolumes = new Dictionary<int, float>();

    static void Main()
    {
        using var synth = new SpeechSynthesizer();

        var voice = synth.GetInstalledVoices()
                         .Select(v => v.VoiceInfo)
                         .FirstOrDefault(v => v.Name.Contains("Tolga", StringComparison.OrdinalIgnoreCase));

        if (voice != null) synth.SelectVoice(voice.Name);

        // Directories and Files
        string outputFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "GelistirilmisSesler");
        if (!Directory.Exists(outputFolder)) Directory.CreateDirectory(outputFolder);

        // Ensure you have a "ding.wav" in your build directory!
        string dingPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ding.wav");

        Console.WriteLine("--- Anons Sistemi Başlatıldı ---");

        while (true)
        {
            Console.Write("\nİsim (Geçmek için 'Enter', çıkmak için 'exit'): ");
            string name = Console.ReadLine()?.Trim();

            if (name?.ToLower() == "exit") break;

            Console.Write("Sipariş (Örn: Americano, Latte veya boş bırakın): ");
            string order = Console.ReadLine()?.Trim();

            // Prevent generating audio if both fields are empty
            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(order))
            {
                Console.WriteLine("[Hata: İsim veya sipariş girmelisiniz.]");
                continue;
            }

            // Normalize filename to handle missing names or orders smoothly
            string safeName = string.IsNullOrWhiteSpace(name) ? "Anonim" : name.Replace(" ", "_");
            string safeOrder = string.IsNullOrWhiteSpace(order) ? "GenelSiparis" : order.Replace(" ", "_");
            string finalPath = Path.Combine(outputFolder, $"{safeName}_{safeOrder}_final.wav");

            // --- 1. DUCK MEDIA VOLUME (Set Spotify & Chrome to 10%) ---
            DuckMediaVolume(0.1f);

            try
            {
                // 2. Always play the Intercom "Ding" first
                if (File.Exists(dingPath))
                {
                    PlayAudio(dingPath);
                }
                else
                {
                    Console.WriteLine("[Uyarı: ding.wav dosyası bulunamadı, es geçiliyor.]");
                }

                // 3. Caching System: Check if the exact audio file already exists
                if (File.Exists(finalPath))
                {
                    Console.WriteLine($"[Kayıttan Oynatılıyor]: {safeName} - {safeOrder}");
                    PlayAudio(finalPath);
                }
                else
                {
                    // 4. Generate New Audio if not cached
                    Console.WriteLine($"[Yeni Ses Oluşturuluyor]: {safeName} - {safeOrder}");
                    string rawPath = Path.Combine(outputFolder, $"{safeName}_{safeOrder}_raw.wav");

                    // Dynamically build the intro (name) and the order phrase
                    string introPhrase = string.IsNullOrWhiteSpace(name)
                        ? ""
                        : $"Sayın <emphasis level='moderate'>{name}</emphasis>, <break time='450ms'/>";

                    string orderPhrase = string.IsNullOrWhiteSpace(order)
                        ? "siparişinizi"
                        : $"{order} siparişinizi";

                    string ssml = $@"
                    <speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='tr-TR'>
                        <voice name='{synth.Voice.Name}'>
                            <prosody rate='0.9' pitch='-1Hz'>
                                {introPhrase}
                                {orderPhrase} bardan alabilirsiniz! 
                                <break time='200ms'/>
                            </prosody>
                        </voice>
                    </speak>";

                    var audioConfig = new SpeechAudioFormatInfo(44100, AudioBitsPerSample.Sixteen, AudioChannel.Mono);

                    synth.SetOutputToWaveFile(rawPath, audioConfig);
                    synth.SpeakSsml(ssml);
                    synth.SetOutputToNull();

                    NormalizeAudio(rawPath, finalPath);
                    File.Delete(rawPath); // Clean up temp file

                    // Play the freshly generated and normalized file
                    PlayAudio(finalPath);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Hata: {ex.Message}");
            }
            finally
            {
                // --- 5. ALWAYS RESTORE MEDIA VOLUME ---
                RestoreMediaVolume();
            }
        }
    }

    // --- Audio Ducking Helper Methods ---

    static void DuckMediaVolume(float targetVolume = 0.1f)
    {
        originalMediaVolumes.Clear();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var sessionManager = device.AudioSessionManager;
            sessionManager.RefreshSessions();

            for (int i = 0; i < sessionManager.Sessions.Count; i++)
            {
                var session = sessionManager.Sessions[i];
                if (session.GetProcessID == 0) continue;

                try
                {
                    using var process = Process.GetProcessById((int)session.GetProcessID);
                    string processName = process.ProcessName.ToLower();

                    // Check for both Spotify and Chrome
                    if (processName == "spotify" || processName == "chrome")
                    {
                        var simpleVolume = session.SimpleAudioVolume;
                        // Save the current volume before lowering it
                        originalMediaVolumes[(int)session.GetProcessID] = simpleVolume.Volume;
                        simpleVolume.Volume = targetVolume;
                    }
                }
                catch
                {
                    // Ignore exceptions for processes we can't access or that just closed
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Ses Kısma Hatası]: {ex.Message}");
        }
    }

    static void RestoreMediaVolume()
    {
        if (originalMediaVolumes.Count == 0) return;

        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var sessionManager = device.AudioSessionManager;
            sessionManager.RefreshSessions();

            for (int i = 0; i < sessionManager.Sessions.Count; i++)
            {
                var session = sessionManager.Sessions[i];
                if (session.GetProcessID != 0 && originalMediaVolumes.TryGetValue((int)session.GetProcessID, out float originalVol))
                {
                    // Restore back to original volume
                    session.SimpleAudioVolume.Volume = originalVol;
                }
            }
        }
        catch { }
        finally
        {
            originalMediaVolumes.Clear();
        }
    }

    // --- Playback and Normalization Methods ---

    static void PlayAudio(string filePath)
    {
        if (!File.Exists(filePath)) return;

        using (var audioFile = new AudioFileReader(filePath))
        using (var outputDevice = new WaveOutEvent())
        {
            outputDevice.Init(audioFile);
            outputDevice.Play();

            // Wait for the audio to finish before moving to the next line of code
            while (outputDevice.PlaybackState == PlaybackState.Playing)
            {
                System.Threading.Thread.Sleep(50);
            }
        }
    }

    static void NormalizeAudio(string inputPath, string outputPath)
    {
        using (var reader = new AudioFileReader(inputPath))
        {
            float max = 0;
            float[] buffer = new float[reader.WaveFormat.SampleRate];
            int read;
            while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                for (int i = 0; i < read; i++)
                {
                    var abs = Math.Abs(buffer[i]);
                    if (abs > max) max = abs;
                }
            }

            if (max == 0 || max > 1.0f) return;

            reader.Position = 0;
            float volumeScale = 0.95f / max;

            var outProvider = new VolumeSampleProvider(reader) { Volume = volumeScale };
            WaveFileWriter.CreateWaveFile16(outputPath, outProvider);
        }
    }
}