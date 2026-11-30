using System;
using System.Threading;
using System.Threading.Tasks;
using AceLand.Lifecycle;
using AceLand.TaskUtils.Handles;

namespace AceLand.TaskUtils.Core
{
    public class PromiseBase<T> : Awaiter<T>
    {
        internal CatchHandle CatchHandle { get; } = new();

        protected Action OnFinal { get; set; }
        
        protected CancellationTokenSource TokenSource;
        protected LinkedTokenSource LinkedTokenSource;
        
        public override void Cancel()
        {
            base.Cancel();
            
            if (TokenSource is { IsCancellationRequested: false })
                TokenSource?.Cancel();
            
            DisposeResources();
        }
        
        protected void DisposeResources()
        {
            CatchHandle.Dispose();
            LinkedTokenSource?.Dispose();
            LinkedTokenSource = null;
            TokenSource?.Dispose();
            TokenSource = null;
        }
        
        protected void OnException(Task t)
        {
            if (t.Exception?.InnerExceptions.Count > 0)
            {
                foreach (var exception in t.Exception.InnerExceptions)
                    CatchHandle.Invoke(exception);

                Exception = t.Exception.InnerExceptions[0]; 
            }
            else
            {
                Exception = t.Exception ?? new Exception("unknown exception");
                CatchHandle.Invoke(Exception);
            }
        }

        protected void OnFinalize(CancellationToken linkedToken)
        {
            IsCompleted = true;
            if (Disposed) return;

            if (OnFinal is not null)
                LifecycleFrame.RunNextFrame(OnFinal, linkedToken);
            if (Continuation is not null)
                LifecycleFrame.RunNextFrame(Continuation, linkedToken);
        }
    }
}
