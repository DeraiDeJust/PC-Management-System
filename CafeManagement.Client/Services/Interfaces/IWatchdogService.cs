namespace CafeManagement.Client.Services.Interfaces;

public interface IWatchdogService : IDisposable
{
    void Start();
    void EnsureWatchdogRunning();
    void SignalCleanExit();
}

