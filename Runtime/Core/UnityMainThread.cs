using System;
using System.Threading;
using UnityEngine;

namespace AceLand.TaskUtils.Core
{
    /// <summary>
    /// Captures the Unity main-thread <see cref="SynchronizationContext"/> so background work can
    /// marshal completion callbacks back onto the main thread, where PlayerLoop-based APIs
    /// (e.g. LifecycleFrame) and user callbacks must run.
    /// </summary>
    internal static class UnityMainThread
    {
        private static SynchronizationContext _context;
        private static int _mainThreadId = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            _context = SynchronizationContext.Current;
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
        }

        internal static bool IsMainThread => Thread.CurrentThread.ManagedThreadId == _mainThreadId;

        /// <summary>
        /// Runs <paramref name="action"/> on the Unity main thread. Executes inline when already on
        /// the main thread (or when no context was captured); otherwise posts to the main-thread context.
        /// </summary>
        internal static void Run(Action action)
        {
            if (action is null) return;

            if (IsMainThread || _context is null)
            {
                action();
                return;
            }

            _context.Post(static state => ((Action)state).Invoke(), action);
        }
    }
}
