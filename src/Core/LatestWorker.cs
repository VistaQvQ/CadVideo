using System;
using System.Threading;

namespace CadVideo.Core
{
    /// <summary>
    /// 与 AutoCAD-CS 相同的“最新帧胜出”工作器：后台只保留一个待处理请求和一个已完成结果，
    /// 过期的中间帧被合并丢弃。此类型不调用任何 CAD API。
    /// </summary>
    public sealed class LatestWorker<TRequest, TResult> : IDisposable
        where TRequest : class where TResult : class
    {
        private readonly object gate = new object();
        private readonly AutoResetEvent signal = new AutoResetEvent(false);
        private readonly Func<TRequest, TResult> calculate;
        private TRequest? pending;
        private TResult? ready;
        private Exception? error;
        private bool stopped;
        private long coalesced, completed;

        public long Coalesced => Interlocked.Read(ref coalesced);
        public long Completed => Interlocked.Read(ref completed);

        public LatestWorker(Func<TRequest, TResult> calculate)
        {
            this.calculate = calculate;
            new Thread(Run) { IsBackground = true, Name = "CadVideo frame preparation",
                              Priority = ThreadPriority.BelowNormal }.Start();
        }

        public void Submit(TRequest request)
        {
            lock (gate)
            {
                if (stopped) return;
                if (pending != null) Interlocked.Increment(ref coalesced);
                pending = request;
                signal.Set();
            }
        }

        public TResult? Take() => Interlocked.Exchange(ref ready, null);
        public Exception? TakeError() => Interlocked.Exchange(ref error, null);

        private void Run()
        {
            try
            {
                while (true)
                {
                    signal.WaitOne();
                    while (true)
                    {
                        TRequest? request;
                        lock (gate) { if (stopped) return; request = pending; pending = null; }
                        if (request == null) break;
                        TResult result;
                        try { result = calculate(request); }
                        catch (Exception ex) { Interlocked.Exchange(ref error, ex); continue; }
                        lock (gate)
                        {
                            if (stopped) return;
                            Interlocked.Exchange(ref ready, result);
                            Interlocked.Increment(ref completed);
                        }
                    }
                }
            }
            finally { signal.Dispose(); }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (stopped) return;
                stopped = true; pending = null;
                Interlocked.Exchange(ref ready, null);
                signal.Set();
            }
        }
    }
}
