using System;
using System.Collections.Generic;
using System.Threading;

namespace Audible {
    // Mixes the playing clips into one stereo stream that Wwise pulls from its audio thread.
    // Clips loop until the manager fades them out; fades are equal power so crossfades do not dip.
    public sealed class AudioMixer {
        public const int SampleRate = 48000;

        private sealed class Voice {
            public AudioClipData Clip;
            public double Position;
            public float Level;
            public float Target;
            public float Step;
        }

        private readonly object sync = new object();
        private readonly List<Voice> voices = new List<Voice>();
        private float[] left = new float[1024];
        private float[] right = new float[1024];
        private long reads;
        private bool sawRightChannel;
        private int monoPulls;

        public long Reads => Interlocked.Read(ref reads);

        // True once Wwise asked for the right channel, i.e. it really plays in stereo.
        public bool Stereo => sawRightChannel;

        public int VoiceCount {
            get { lock (sync) return voices.Count; }
        }

        // Fades the clip in and every other clip out.
        public void Play(AudioClipData clip, float fadeSeconds) {
            float step = 1f / (fadeSeconds * SampleRate);
            lock (sync) {
                foreach (Voice voice in voices) {
                    voice.Target = 0f;
                    voice.Step = step;
                }

                voices.Add(new Voice { Clip = clip, Level = 0f, Target = 1f, Step = step });
            }
        }

        public void FadeOutAll(float fadeSeconds) {
            float step = 1f / (fadeSeconds * SampleRate);
            lock (sync) {
                foreach (Voice voice in voices) {
                    voice.Target = 0f;
                    voice.Step = step;
                }
            }
        }

        // Seconds until the newest clip wraps around to its start.
        public double SecondsLeftInCurrent() {
            lock (sync) {
                if (voices.Count == 0)
                    return double.MaxValue;

                Voice voice = voices[voices.Count - 1];
                return (voice.Clip.Frames - voice.Position) / voice.Clip.SampleRate;
            }
        }

        public void AddPlayingPaths(ICollection<string> into) {
            lock (sync) {
                foreach (Voice voice in voices)
                    into.Add(voice.Clip.Path);
            }
        }

        public void ProvideFormat(uint playingId, AkAudioFormat format) {
            format.channelConfig.SetStandard((uint)AkSoundEngine.AK_SPEAKER_SETUP_STEREO);
            format.uSampleRate = SampleRate;
        }

        // Wwise calls this once per channel for every buffer: channel 0 first, then channel 1.
        public bool ProvideSamples(uint playingId, uint channelIndex, float[] samples) {
            try {
                if (channelIndex == 0) {
                    Render(samples.Length);
                    Interlocked.Increment(ref reads);

                    // If the right channel never gets asked for, Wwise is playing us in mono: fold both sides in.
                    if (!sawRightChannel && ++monoPulls > 8) {
                        for (int i = 0; i < samples.Length; i++)
                            samples[i] = (left[i] + right[i]) * 0.5f;
                        return true;
                    }

                    Array.Copy(left, samples, samples.Length);
                }
                else {
                    sawRightChannel = true;
                    Array.Copy(right, samples, samples.Length);
                }
            }
            catch (Exception) {
                Array.Clear(samples, 0, samples.Length);
            }

            return true;
        }

        private void Render(int frames) {
            if (left.Length < frames) {
                left = new float[frames];
                right = new float[frames];
            }

            Array.Clear(left, 0, frames);
            Array.Clear(right, 0, frames);

            lock (sync) {
                for (int v = voices.Count - 1; v >= 0; v--) {
                    Voice voice = voices[v];
                    MixVoice(voice, frames);

                    if (voice.Target == 0f && voice.Level == 0f)
                        voices.RemoveAt(v);
                }
            }

            for (int i = 0; i < frames; i++) {
                left[i] = Math.Max(-1f, Math.Min(1f, left[i]));
                right[i] = Math.Max(-1f, Math.Min(1f, right[i]));
            }
        }

        private void MixVoice(Voice voice, int frames) {
            AudioClipData clip = voice.Clip;
            short[] data = clip.Samples;
            int channels = clip.Channels;
            int length = clip.Frames;
            double step = (double)clip.SampleRate / SampleRate;
            double position = voice.Position;
            float level = voice.Level;
            const float scale = 1f / 32768f;

            for (int i = 0; i < frames; i++) {
                if (level < voice.Target) {
                    level = Math.Min(voice.Target, level + voice.Step);
                }
                else if (level > voice.Target) {
                    level = Math.Max(voice.Target, level - voice.Step);
                }

                if (level <= 0f && voice.Target == 0f)
                    break;

                float gain = (float)Math.Sin(level * Math.PI * 0.5);

                int a = (int)position;
                int b = a + 1 >= length ? 0 : a + 1;
                float t = (float)(position - a);

                float l = data[a * channels] + (data[b * channels] - data[a * channels]) * t;
                float r = channels == 2 ? data[a * 2 + 1] + (data[b * 2 + 1] - data[a * 2 + 1]) * t : l;

                left[i] += l * scale * gain;
                right[i] += r * scale * gain;

                position += step;
                while (position >= length)
                    position -= length;
            }

            voice.Position = position;
            voice.Level = level;
        }
    }
}