using System;
using System.Threading;
using ReLogic.Threading;

namespace Nitrate.API.Threading;

/// <summary>
///     A faster reimplementation of <see cref="FastParallel" />.
/// </summary>
/// <seealso cref="FastParallel" />
public static class FasterParallel
{
    private class RangeTask
    {
        private readonly ParallelForAction action;
        private readonly object? context;
        private readonly CountdownEvent countdownEvent;
        private readonly int fromInclusive;
        private readonly int toExclusive;

        public RangeTask(ParallelForAction action, int fromInclusive, int toExclusive, object? context, CountdownEvent countdownEvent)
        {
            this.action = action;
            this.fromInclusive = fromInclusive;
            this.toExclusive = toExclusive;
            this.context = context;
            this.countdownEvent = countdownEvent;
        }

        public void Invoke()
        {
            try
            {
                if (fromInclusive == toExclusive)
                {
                    return;
                }

                action(fromInclusive, toExclusive, context);
            }
            finally
            {
                countdownEvent.Signal();
            }
        }
    }

    /// <summary>
    ///     below this many items dispatching to the thread pool and waiting on the 
    ///     barrier costs more than just running the work on the calling thread
    /// </summary>    
    private const int min_items_per_task = 64;
    /// <summary>
    ///     how many tasks to create per worker
    ///     splitting into exactly one range per worker makes the barrier wait for whichever core is slowest
    ///     (on a CPU with P-cores and E-cores that is always an E-core)
    ///     and the whole call then takes longer than running serially on a performance core would have
    ///     handing the pool several smaller ranges per worker lets a fast core simply take more of them
    /// </summary>
    private const int tasks_per_worker = 4;

    /// <summary>
    ///     A faster reimplementation of <see cref="FastParallel.For" />.
    /// </summary>
    public static void For(int fromInclusive, int toExclusive, ParallelForAction callback, object? context = null)
    {
        var rangeLength = toExclusive - fromInclusive;

        if (rangeLength <= 0)
        {
            return;
        }

        if (rangeLength <= min_items_per_task || Environment.ProcessorCount <= 2)
        {
            callback(fromInclusive, toExclusive, context);

            return;
        }

        var workers = Math.Max(1, Environment.ProcessorCount - 1);
        var initialCount = Math.Clamp(rangeLength / min_items_per_task, 1, workers * tasks_per_worker);
        var rangeLengthPerTask = rangeLength / initialCount;
        var remainder = rangeLength % initialCount;
        CountdownEvent countdownEvent = new(initialCount);
        var currentRangeStart = toExclusive;

        for (var i = initialCount - 1; i >= 0; --i)
        {
            var rangeLengthForTask = rangeLengthPerTask;

            if (i < remainder)
            {
                rangeLengthForTask++;
            }

            currentRangeStart -= rangeLengthForTask;
            var rangeStart = currentRangeStart;
            var rangeEnd = rangeStart + rangeLengthForTask;
            RangeTask rangeTask = new(callback, rangeStart, rangeEnd, context, countdownEvent);

            if (i < 1)
            {
                InvokeTask(rangeTask);
            }
            else
            {
                ThreadPool.QueueUserWorkItem(InvokeTask, rangeTask);
            }
        }

        countdownEvent.Wait();
    }

    private static void InvokeTask(object? context)
    {
        (context as RangeTask)?.Invoke();
    }
}
