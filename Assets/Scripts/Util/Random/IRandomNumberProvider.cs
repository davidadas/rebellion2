using System.Collections.Generic;

namespace Rebellion.Util.Random
{
    /// <summary>
    /// Provides random number generation for simulation systems.
    /// Allows deterministic testing via fixed sequences.
    /// </summary>
    public interface IRandomNumberProvider
    {
        /// <summary>
        /// Returns a random double in the range [0.0, 1.0).
        /// </summary>
        /// <returns>The result of next double.</returns>
        double NextDouble();

        /// <summary>
        /// Returns a random integer in the range [min, max).
        /// </summary>
        /// <param name="min">The min.</param>
        /// <param name="max">The max.</param>
        /// <returns>The result of next int.</returns>
        int NextInt(int min, int max);
    }

    /// <summary>
    /// Production implementation using System.Random with seeded initialization.
    /// Tracks underlying draws so a save can record where the stream is and a
    /// load can fast-forward back to the same position.
    /// </summary>
    public class SystemRandomProvider : IRandomNumberProvider
    {
        private readonly System.Random _rng;

        // Retain raw samples, since the retried action may request different bounds.
        private List<int> _samples;
        private int _cursor;
        private bool _recording;

        /// <summary>
        /// Gets the seed actually used to initialize this stream, independently of mutable game settings.
        /// </summary>
        public int Seed { get; }

        /// <summary>
        /// The number of underlying seeded draws consumed. Persist this with the
        /// seed to resume an RNG stream at the same position after a save/load.
        /// </summary>
        public long CallCount { get; private set; }

        /// <summary>
        /// Creates a random provider with the specified seed, optionally fast-forwarded
        /// to the given call position.
        /// </summary>
        /// <param name="seed">Seed value for deterministic output.</param>
        /// <param name="advanceTo">Number of underlying draws to discard before use, restoring a previous call position.</param>
        public SystemRandomProvider(int seed, long advanceTo = 0)
        {
            Seed = seed;
            _rng = new System.Random(seed);
            for (long i = 0; i < advanceTo; i++)
                _rng.Next();
            CallCount = advanceTo;
        }

        /// <summary>
        /// Starts a reversible sequence at the current logical stream position.
        /// </summary>
        internal void BeginCheckpoint()
        {
            if (_recording)
                throw new System.InvalidOperationException(
                    "A random checkpoint is already active."
                );
            _samples ??= new List<int>();
            _samples.RemoveRange(0, _cursor);
            _cursor = 0;
            _recording = true;
        }

        /// <summary>
        /// Replays only the provisional samples on rollback, preserving any unread suffix.
        /// </summary>
        /// <param name="rollback">Whether to undo the draws since the checkpoint.</param>
        internal void EndCheckpoint(bool rollback)
        {
            if (!_recording)
                throw new System.InvalidOperationException("No random checkpoint is active.");
            _recording = false;
            if (rollback)
            {
                CallCount -= _cursor;
                _cursor = 0;
            }
            else if (_cursor == _samples.Count)
            {
                _samples.Clear();
                _cursor = 0;
            }
        }

        /// <summary>
        /// Reads a buffered sample or draws and records the next sample during preparation.
        /// </summary>
        /// <returns>The next unscaled sample in the seeded sequence.</returns>
        private int NextRawSample()
        {
            if (_cursor == _samples.Count)
            {
                if (!_recording)
                    return _rng.Next();
                _samples.Add(_rng.Next());
            }
            return _samples[_cursor++];
        }

        /// <summary>
        /// Generates the next random floating-point value.
        /// </summary>
        /// <returns>A random value greater than or equal to zero and less than one.</returns>
        public double NextDouble()
        {
            CallCount++;
            if (!_recording && (_samples == null || _cursor == _samples.Count))
                return _rng.NextDouble();
            return NextRawSample() * (1.0 / int.MaxValue);
        }

        /// <summary>
        /// Generates the next random integer within the requested range.
        /// </summary>
        /// <param name="min">The inclusive lower bound.</param>
        /// <param name="max">The exclusive upper bound.</param>
        /// <returns>A random integer within the requested range.</returns>
        public int NextInt(int min, int max)
        {
            if (!_recording && (_samples == null || _cursor == _samples.Count))
            {
                int value = _rng.Next(min, max);
                CallCount += (long)max - min > int.MaxValue ? 2 : 1;
                return value;
            }
            if (min > max)
                throw new System.ArgumentOutOfRangeException(nameof(min));

            // Match seeded System.Random.Next, including its two-draw signed wide range.
            long range = (long)max - min;
            if (range <= int.MaxValue)
                return min + (int)(NextDouble() * range);

            int sample = NextRawSample();
            if (NextRawSample() % 2 == 0)
                sample = -sample;
            CallCount += 2;
            double fraction = ((double)sample + (int.MaxValue - 1)) / (2.0 * int.MaxValue - 1);
            return (int)((long)(fraction * range) + min);
        }
    }
}
