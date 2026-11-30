using System;
using System.Threading;
using System.Threading.Tasks;
using AceLand.Lifecycle;
using AceLand.TaskUtils.Core;

namespace AceLand.TaskUtils
{
    public sealed partial class Promise : PromiseBase<bool>
    {
        internal static Promise Create<TException>(Task task,
            Action thenAction = null,
            Func<Task> thenTask = null,
            Action<TException> catchAction = null,
            Action finalAction = null)
            where TException : Exception
        {
            var p = new Promise();
            
            if (thenAction is not null) p.Then(thenAction);
            if (thenTask is not null) p.Then(thenTask);
            if (catchAction is not null) p.Catch(catchAction);
            if (finalAction is not null) p.Final(finalAction);
            p.HandleTask(task);
            return p;
        }

        public override void Cancel()
        {
            base.Cancel();
            OnSuccess = null;
            OnSuccessTask = null;
        }
        
        private Action OnSuccess { get; set; }
        private Func<Task> OnSuccessTask { get; set; }

        public Promise Then(Action onSuccess)
        {
            if (Disposed || IsCanceled) return this;
            
            if (IsSuccess)
            {
                LifecycleFrame.RunNextFrame(onSuccess);
                return this;
            }

            OnSuccess += onSuccess;
            return this;
        }
        
        public Promise Then(Func<Task> onSuccess)
        {
            if (Disposed || IsCanceled) return this;

            OnSuccessTask += onSuccess;
            return this;
        }
        
        public Promise Catch(Action<Exception> onError)
        {
            if (Disposed || IsCanceled) return this;
            
            if (IsFault)
            {
                LifecycleFrame.RunNextFrame(() => onError?.Invoke(Exception));
                return this;
            }

            CatchHandle.AddHandler(onError);
            return this;
        }
        
        public Promise Catch<TException>(Action<TException> onError)
            where TException : Exception
        {
            if (Disposed || IsCanceled) return this;
            
            if (IsFault)
            {
                if (Exception is TException targetException)
                    LifecycleFrame.RunNextFrame(() => onError?.Invoke(targetException));
                
                return this;
            }

            CatchHandle.AddHandler(onError);
            return this;
        }
        
        public Promise Final(Action onFinal)
        {
            if (Disposed) return this;

            if (IsCompleted)
            {
                LifecycleFrame.RunNextFrame(onFinal);
                return this;
            }

            OnFinal += onFinal;
            return this;
        }

        private void HandleTask(Task task)
        {
            TokenSource = new CancellationTokenSource();
            LinkedTokenSource = LifecycleToken.CreateLinked(TokenSource.Token);
            var linkedToken = LinkedTokenSource.Token;

            // The task itself keeps running on a background thread (concurrency preserved).
            // Only the completion dispatch is marshalled back to the Unity main thread, where
            // LifecycleFrame / PlayerLoop APIs and user callbacks must run.
            _ = AwaitTask(task, linkedToken);
        }

        private async Task AwaitTask(Task task, CancellationToken linkedToken)
        {
            try { await task.ConfigureAwait(false); }
            catch { /* status inspected in Finalize */ }

            Task successTask = null;
            if (!task.IsCanceled && !task.IsFaulted && OnSuccessTask is not null)
            {
                successTask = OnSuccessTask();
                if (successTask is not null)
                {
                    try { await successTask.ConfigureAwait(false); }
                    catch { /* status inspected in Finalize */ }
                }
            }

            UnityMainThread.Run(() => Finalize(task, successTask, linkedToken));
        }

        private void Finalize(Task task, Task successTask, CancellationToken linkedToken)
        {
            if (task.IsCanceled)
            {
                Cancel();
            }
            else if (task.IsFaulted)
            {
                OnException(task);
                Fault();
            }
            else
            {
                Result = true;

                if (successTask is { IsFaulted: true } && successTask.Exception?.InnerExceptions.Count > 0)
                {
                    OnException(successTask);
                    Fault();
                }

                if (!IsFault)
                {
                    if (OnSuccess is not null)
                        LifecycleFrame.RunNextFrame(OnSuccess, linkedToken);
                    Success();
                }
            }

            OnFinalize(linkedToken);
            DisposeResources();
        }

        public static implicit operator Promise(Task task) => Create<Exception>(task);
        public static implicit operator Task(Promise promise) => promise.AsTask();
    }
}
