namespace AnimeStudio.Packages.Download;

/// <summary>Async pause switch. Transfers wait at the gate between buffers while paused.</summary>
public sealed class PauseGate
{
    private readonly object _lock = new();
    private TaskCompletionSource _open = NewOpen();

    /// <summary>True while paused.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>Raised when the state changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Pauses transfers.</summary>
    public void Pause()
    {
        lock (_lock)
        {
            if (IsPaused) return;
            IsPaused = true;
            _open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Resumes transfers.</summary>
    public void Resume()
    {
        TaskCompletionSource toRelease;
        lock (_lock)
        {
            if (!IsPaused) return;
            IsPaused = false;
            toRelease = _open;
        }
        toRelease.TrySetResult();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Toggles the state.</summary>
    public void Toggle()
    {
        if (IsPaused) Resume();
        else Pause();
    }

    /// <summary>Completes immediately when running, otherwise when resumed or cancelled.</summary>
    public Task WaitAsync(CancellationToken cancellationToken)
    {
        Task task;
        lock (_lock) task = _open.Task;
        return task.IsCompleted ? Task.CompletedTask : task.WaitAsync(cancellationToken);
    }

    private static TaskCompletionSource NewOpen()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        tcs.SetResult();
        return tcs;
    }
}
