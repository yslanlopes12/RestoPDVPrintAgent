using System.Threading;
using Restopdv.PrintAgent.Core.Interfaces;

namespace Restopdv.PrintAgent.Infrastructure.Startup;

/// <summary>
/// Gerenciador de instância única usando Mutex + EventWaitHandle para sinalização
/// </summary>
public class MutexSingleInstanceManager : ISingleInstanceManager, IDisposable
{
    private const string MutexName = "Global\\RestopdvPrintAgent_SingleInstance_v1";
    private const string SignalEventName = "Global\\RestopdvPrintAgent_ShowWindow_v1";

    private Mutex? _mutex;
    private EventWaitHandle? _signalEvent;
    private bool _hasMutex = false;
    private Action? _onSecondInstance;
    private Thread? _monitorThread;
    private volatile bool _stopMonitoring = false;

    public bool TryAcquire()
    {
        try
        {
            _mutex = new Mutex(true, MutexName, out var createdNew);
            _hasMutex = createdNew;

            if (createdNew)
            {
                // Cria evento para sinalização entre instâncias
                _signalEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SignalEventName);
                StartMonitoring();
            }
            else
            {
                // Outra instância já está rodando - abre evento existente
                try
                {
                    _signalEvent = EventWaitHandle.OpenExisting(SignalEventName);
                }
                catch
                {
                    // Evento não existe ainda
                }
            }

            return createdNew;
        }
        catch
        {
            return false;
        }
    }

    private void StartMonitoring()
    {
        _stopMonitoring = false;
        _monitorThread = new Thread(MonitorSignal)
        {
            IsBackground = true,
            Name = "SingleInstanceMonitor"
        };
        _monitorThread.Start();
    }

    private void MonitorSignal()
    {
        if (_signalEvent == null) return;

        var handles = new WaitHandle[] { _signalEvent };

        while (!_stopMonitoring)
        {
            try
            {
                // Aguarda sinal com timeout para poder verificar _stopMonitoring
                var index = WaitHandle.WaitAny(handles, 1000);
                if (index == 0 && !_stopMonitoring)
                {
                    _onSecondInstance?.Invoke();
                }
            }
            catch (ObjectDisposedException)
            {
                break; // Evento foi disposed
            }
            catch
            {
                // Ignora outros erros, continua monitorando
                Thread.Sleep(100);
            }
        }
    }

    public void Release()
    {
        _stopMonitoring = true;

        // Sinaliza para acordar o monitor se estiver esperando
        try { _signalEvent?.Set(); } catch { }

        if (_monitorThread != null && _monitorThread.IsAlive)
        {
            _monitorThread.Join(2000); // Timeout para evitar hang no shutdown
        }

        if (_hasMutex && _mutex != null)
        {
            try { _mutex.ReleaseMutex(); } catch { }
            _hasMutex = false;
        }
        _mutex?.Dispose();
        _mutex = null;

        _signalEvent?.Dispose();
        _signalEvent = null;
    }

    public bool SignalExistingInstance()
    {
        try
        {
            // Abre evento existente e sinaliza
            using var existingEvent = EventWaitHandle.OpenExisting(SignalEventName);
            existingEvent.Set();
            return true;
        }
        catch
        {
            // Evento não existe = nenhuma instância rodando ou versão incompatível
            return false;
        }
    }

    public void OnSecondInstance(Action callback)
    {
        _onSecondInstance = callback;
    }

    public void Dispose()
    {
        Release();
    }
}