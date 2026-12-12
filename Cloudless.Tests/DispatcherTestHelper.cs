using System.Windows.Threading;

namespace Cloudless.Tests;

internal static class DispatcherTestHelper
{
    internal static void WaitForTask(Task task, Dispatcher dispatcher, string timeoutMessage)
    {
        if (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            var timeout = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
            {
                Interval = TimeSpan.FromSeconds(30)
            };
            timeout.Tick += (_, _) => frame.Continue = false;
            timeout.Start();
            task.ContinueWith(_ => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)), TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
            timeout.Stop();
        }

        if (!task.IsCompleted)
            throw new TimeoutException(timeoutMessage);

        task.GetAwaiter().GetResult();
    }

    internal static T WaitForTask<T>(Task<T> task, Dispatcher dispatcher, string timeoutMessage)
    {
        WaitForTask((Task)task, dispatcher, timeoutMessage);
        return task.GetAwaiter().GetResult();
    }
}
