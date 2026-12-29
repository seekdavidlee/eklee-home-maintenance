using Eklee.HomeMaintenance.Models;

namespace Eklee.HomeMaintenance.Services;

public sealed class JobExecutionGate
{
    private readonly Lock sync = new();
    private bool runningJob;
    private bool restoring;

    public IDisposable EnterJob()
    {
        lock (sync)
        {
            if (restoring) throw new ApiException(409, ErrorCode.CONFLICT, "A database restore is in progress.");
            if (runningJob) throw new ApiException(409, ErrorCode.CONFLICT, "A job is already running.");
            runningJob = true;
            return new Lease(() => { lock (sync) runningJob = false; });
        }
    }

    public IDisposable EnterRestore()
    {
        lock (sync)
        {
            if (restoring || runningJob) throw new ApiException(409, ErrorCode.CONFLICT, "Wait for running jobs to finish before restoring.");
            restoring = true;
            return new Lease(() => { lock (sync) restoring = false; });
        }
    }

    private sealed class Lease(Action release) : IDisposable
    {
        private Action? release = release;
        public void Dispose() => Interlocked.Exchange(ref release, null)?.Invoke();
    }
}