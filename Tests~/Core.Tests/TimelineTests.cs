using System;
using System.Runtime.InteropServices;
using ansekai;
using Xunit;

public class TimelineTests
{
    static void near(double expected, double actual)
    {
        Assert.True(Math.Abs(expected - actual) < 1e-9, expected + " is not " + actual);
    }

    [Fact]
    public void blends_between_the_two_snapshots_around_a_time()
    {
        var line = new Timeline(3);
        var output = new double[3];

        Assert.False(line.sample(10, output));

        // The snapshots come out of order
        line.push(101.0, new[] { 10.0, 4.0, -3.0 });
        line.push(100.0, new[] { 0.0, 0.0, 3.0 });

        Assert.True(line.sample(100.25, output));
        near(2.5, output[0]);
        near(1.0, output[1]);

        // Before the first and after the last the sides are those
        line.sample(50, output);
        near(0, output[0]);
        line.sample(500, output);
        near(10, output[0]);
        near(4, output[1]);
    }

    [Fact]
    public void an_angle_turns_the_short_way_around()
    {
        var line = new Timeline(3);
        var output = new double[3];

        line.push(100, new[] { 0.0, 0.0, 3.0 });
        line.push(101, new[] { 0.0, 0.0, -3.0 });

        // From 3 to -3 radians the short way goes across pi, not through zero
        line.sample(100.5, output, 1u << 2);
        Assert.True(Math.Abs(Math.Abs(output[2]) - Math.PI) < 1e-6);

        line.sample(100.5, output);
        near(0, output[2]);
    }

    [Fact]
    public void a_time_that_is_no_number_has_no_place_in_the_line()
    {
        var line = new Timeline(1);
        var output = new double[1];

        line.push(double.NaN, new[] { 1.0 });
        Assert.False(line.sample(100, output));

        line.push(100, new[] { 1.0 });
        line.push(double.PositiveInfinity, new[] { 9.0 });
        line.push(101, new[] { 2.0 });
        Assert.True(line.sample(double.NaN, output));
        near(2, output[0]);
        line.sample(500, output);
        near(2, output[0]);
    }

    [Fact]
    public void old_snapshots_go_and_the_two_newest_stay()
    {
        var line = new Timeline(1, 1.0);
        var output = new double[1];

        line.push(100, new[] { 1.0 });
        line.push(101, new[] { 2.0 });
        line.push(103, new[] { 3.0 });

        line.sample(100, output);
        near(2, output[0]);

        line.clear();
        Assert.False(line.sample(103, output));
    }

    [Fact]
    public void refuses_the_wrong_number_of_numbers()
    {
        var line = new Timeline(3);

        Assert.Throws<ArgumentException>(() => line.push(1, new[] { 1.0 }));
        Assert.Throws<ArgumentException>(() => line.sample(1, new double[2]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Timeline(0));
    }

    [DllImport("ansekai")]
    static extern IntPtr ansekai_timeline_create(UIntPtr count, double kept_seconds);

    [DllImport("ansekai")]
    static extern void ansekai_timeline_destroy(IntPtr timeline);

    [DllImport("ansekai")]
    static extern void ansekai_timeline_push(IntPtr timeline, double time, double[] values);

    [DllImport("ansekai")]
    static extern int ansekai_timeline_sample(IntPtr timeline, double time, uint angles, double[] output);

    // The same snapshots through the timeline of the native SDK and this one give the same numbers
    [SkippableFact]
    public void gives_what_the_native_timeline_gives()
    {
        Skip.IfNot(TestLibrary.available, "ANSEKAI_LIB names no libansekai");

        var random = new Random(7);
        var managed = new Timeline(4, 0.5);
        IntPtr native = ansekai_timeline_create((UIntPtr)4, 0.5);

        try
        {
            double time = 1000;

            for (int step = 0; step < 200; step++)
            {
                time += random.NextDouble() * 0.2;

                var values = new[] { random.NextDouble() * 100, random.NextDouble() * 100, random.NextDouble() * 6 - 3, random.NextDouble() * 6 - 3 };

                managed.push(time, values);
                ansekai_timeline_push(native, time, values);

                // A sample at a time somewhere in the history and sometimes outside it
                double at = time - random.NextDouble() * 0.8;
                uint angles = (uint)random.Next(0, 16);
                var a = new double[4];
                var b = new double[4];

                Assert.Equal(ansekai_timeline_sample(native, at, angles, b) != 0, managed.sample(at, a, angles));

                for (int index = 0; index < 4; index++)
                {
                    Assert.True(Math.Abs(a[index] - b[index]) < 1e-9, "step " + step + " number " + index + ": " + a[index] + " and " + b[index]);
                }
            }
        }
        finally
        {
            ansekai_timeline_destroy(native);
        }
    }
}
