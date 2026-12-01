#nullable enable
using System;

/// <summary>Runs the Android controller managed checks outside Unity.</summary>
internal static class Program
{
    /// <summary>Runs the frame merge and result retention checks.</summary>
    /// <returns>Zero when every check passed; one when a check failed.</returns>
    private static int Main()
    {
        try
        {
            FrameChecks.Run();
            StatsRetentionChecks.Run();
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("FAIL: " + exception.Message);
            return 1;
        }
        Console.WriteLine("PASS: Android controller managed checks");
        return 0;
    }
}
