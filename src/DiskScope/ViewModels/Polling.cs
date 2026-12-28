namespace DiskScope.ViewModels;

internal static class Polling
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    /// <summary>Waits for work in the background and calls <paramref name="update"/> ten times a second meanwhile.</summary>
    public static async Task<T> WaitAsync<T>(Task<T> work, Action update)
    {
        do
        {
            update();
        } while (await Task.WhenAny(work, Task.Delay(Interval)) != work);
        return await work;
    }
}
