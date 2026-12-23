using System;
using System.Collections.Generic;

namespace ansekai
{
    // Snapshots of numbers by the time of a room, like x, y, z and the turn of another player taken from the state of the room
    // Push them with the time of each change, sample them at Room.render_time and the player moves smoothly a little behind the server
    // It is plain C#, the same on every platform, and follows the timeline of the native SDK
    public sealed class Timeline
    {
        readonly struct Snapshot
        {
            public readonly double time;
            public readonly double[] values;

            public Snapshot(double time, double[] values)
            {
                this.time = time;
                this.values = values;
            }
        }

        readonly List<Snapshot> snapshots_ = new List<Snapshot>();
        readonly double kept_seconds_;

        // count numbers in every snapshot, kept_seconds of them stay behind the newest, 1 when it is 0 or less
        public Timeline(int count, double kept_seconds = 1)
        {
            if (count <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }

            this.count = count;
            kept_seconds_ = kept_seconds > 0 ? kept_seconds : 1;
        }

        // The numbers in every snapshot
        public int count { get; }

        // Add a snapshot, one older than the newest goes in its place, the ones older than the kept time go but the two newest always stay
        // A time that is no number has no place in the line, such a snapshot is dropped
        public void push(double time, double[] values)
        {
            if (values == null || values.Length < count)
            {
                throw new ArgumentException("a snapshot holds " + count + " numbers", nameof(values));
            }

            if (double.IsNaN(time) || double.IsInfinity(time))
            {
                return;
            }

            var copy = new double[count];

            Array.Copy(values, copy, count);

            int index = snapshots_.Count;

            while (index > 0 && snapshots_[index - 1].time > time)
            {
                index--;
            }

            snapshots_.Insert(index, new Snapshot(time, copy));

            double newest = snapshots_[snapshots_.Count - 1].time;

            while (snapshots_.Count > 2 && snapshots_[0].time < newest - kept_seconds_)
            {
                snapshots_.RemoveAt(0);
            }
        }

        // Write the numbers at a time to output, blended between the two snapshots around it, false while there is none
        // Before the first snapshot and after the last one the sides are that snapshot, a time that is no number gives the last
        // Bit i of angles marks number i as an angle in radians, it turns the short way around
        public bool sample(double time, double[] output, uint angles = 0)
        {
            if (output == null || output.Length < count)
            {
                throw new ArgumentException("the output holds " + count + " numbers", nameof(output));
            }

            if (snapshots_.Count == 0)
            {
                return false;
            }

            var first = snapshots_[0];
            var last = snapshots_[snapshots_.Count - 1];

            if (time <= first.time)
            {
                Array.Copy(first.values, output, count);

                return true;
            }

            if (time >= last.time || double.IsNaN(time))
            {
                Array.Copy(last.values, output, count);

                return true;
            }

            int after = snapshots_.Count - 1;

            while (snapshots_[after - 1].time > time)
            {
                after--;
            }

            var from = snapshots_[after - 1];
            var to = snapshots_[after];
            double amount = (time - from.time) / (to.time - from.time);

            for (int index = 0; index < count; index++)
            {
                double start = from.values[index];
                double end = to.values[index];

                if (index < 32 && (angles & (1u << index)) != 0)
                {
                    // The short way around: the difference is brought into half a turn either way
                    double turn = Math.IEEERemainder(end - start, 2 * Math.PI);

                    output[index] = start + turn * amount;
                }
                else
                {
                    output[index] = start + (end - start) * amount;
                }
            }

            return true;
        }

        public void clear()
        {
            snapshots_.Clear();
        }
    }
}
