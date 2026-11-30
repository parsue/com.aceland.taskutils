using System;
using System.Threading;
using System.Threading.Tasks;
using AceLand.Lifecycle;
using AceLand.TaskUtils.Core;

namespace AceLand.TaskUtils
{
    public sealed class Promise<T> : PromiseBase<T>
    {
        internal static Promise<T> Create<TException>(Task<T> task,
            Action<T> thenAction = null,
            Func<T, Task> thenTask = null,
            Action<TException> catchAction = null, 
            Action finalAction = null)
            where TException : Exception
        {
            var p = new Promise<T>();
            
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
        
        private Action<T> OnSuccess { get; set; }
        private Func<T, Task> OnSuccessTask { get; set; }
        
        public Promise<T> Then(Action<T> onSuccess)
        {
            if (IsCanceled || Disposed) return this;
            
            if (IsSuccess)
            {
                LifecycleFrame.RunNextFrame(() => onSuccess?.Invoke(Result));
                return this;
            }
            
            OnSuccess += onSuccess;
            return this;
        }
        
        public Promise<T> Then(Func<T, Task> onSuccess)
        {
            if (IsCanceled || Disposed) return this;

            OnSuccessTask += onSuccess;
            return this;
        }
        
        public Promise<T> Catch(Action<Exception> onError)
        {
            if (IsCanceled || Disposed) return this;
            
            if (IsFault)
            {
                LifecycleFrame.RunNextFrame(() => CatchHandle?.Invoke(Exception));
                return this;
            }
            
            CatchHandle.AddHandler(onError);
            return this;
        }
        
        public Promise<T> Catch<TException>(Action<TException> onError)
            where TException : Exception
        {
            if (IsCanceled || Disposed) return this;
            
            if (IsFault)
            {
                if (Exception is TException targetException)
                    LifecycleFrame.RunNextFrame(() => onError?.Invoke(targetException));
                return this;
            }
            
            CatchHandle.AddHandler(onError);
            return this;
        }
        
        public Promise<T> Final(Action onFinal)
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

        private void HandleTask(Task<T> task)
        {
            TokenSource = new CancellationTokenSource();
            LinkedTokenSource = LifecycleToken.CreateLinked(TokenSource.Token);
            var linkedToken = LinkedTokenSource.Token;

            // The task itself keeps running on a background thread (concurrency preserved).
            // Only the completion dispatch is marshalled back to the Unity main thread, where
            // LifecycleFrame / PlayerLoop APIs and user callbacks must run.
            _ = AwaitTask(task, linkedToken);
        }

        private async Task AwaitTask(Task<T> task, CancellationToken linkedToken)
        {
            try { await task.ConfigureAwait(false); }
            catch { /* status inspected in Finalize */ }

            Task successTask = null;
            if (!task.IsCanceled && !task.IsFaulted)
            {
                Result = task.Result;

                if (OnSuccessTask is not null)
                {
                    successTask = OnSuccessTask(Result);
                    if (successTask is not null)
                    {
                        try { await successTask.ConfigureAwait(false); }
                        catch { /* status inspected in Finalize */ }
                    }
                }
            }

            UnityMainThread.Run(() => Finalize(task, successTask, linkedToken));
        }

        private void Finalize(Task<T> task, Task successTask, CancellationToken linkedToken)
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
                if (successTask is { IsFaulted: true })
                {
                    OnException(successTask);
                    Fault();
                }

                if (!IsFault)
                {
                    if (OnSuccess is not null)
                        LifecycleFrame.RunNextFrame(() => OnSuccess?.Invoke(Result), linkedToken);
                    Success();
                }
            }

            OnFinalize(linkedToken);
            DisposeResources();
        }

        public static implicit operator Promise(Promise<T> promise) => promise.AsTask();
        public static implicit operator Promise<T>(Task<T> task) => Create<Exception>(task);
        public static implicit operator Task<T>(Promise<T> promise) => promise.AsTask();
    }
}
