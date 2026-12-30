using Crestron.SimplSharp;
using goblin_tools.Logging;
using goblin_tools.Logging.LoggingTypes;
using GoblinApplication.SystemPower;

namespace CombinableAppService;

/// <summary>
/// System state/power management app.
/// </summary>
internal class CombinableSystemPowerApp : ISystemPowerApp, IDisposable
{
    private const long _TimerInterval = 59000;
    private readonly CTimer _autoOffTimer;
    private DateTime _autoOffTime = DateTime.Today;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="CombinableSystemPowerApp"/> class.
    /// </summary>
    public CombinableSystemPowerApp()
    {
        AutoShutdownEnabled = true;
        _autoOffTimer = new CTimer(AutoOffTimer_Elapsed, _TimerInterval);
    }

    /// <summary>
    /// Finalizes an instance of the <see cref="CombinableSystemPowerApp"/> class.
    /// </summary>
    ~CombinableSystemPowerApp()
    {
        // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        Dispose(false);
    }

    /// <inheritdoc/>
    public event EventHandler? SystemStateChanged;

    /// <inheritdoc/>
    public bool CurrentSystemState { get; private set; }

    /// <inheritdoc/>
    public bool AutoShutdownEnabled { get; private set; }

    public string Id { get; init; } = string.Empty;

    /// <inheritdoc/>
    public void AutoShutdownDisable()
    {
        AutoShutdownEnabled = false;
    }

    /// <inheritdoc/>
    public void AutoShutdownEnable()
    {
        AutoShutdownEnabled = true;
    }

    /// <inheritdoc/>
    public void SetActive()
    {
        if (!CurrentSystemState)
        {
            CurrentSystemState = true;
            NotifyChange();
        }
    }

    /// <inheritdoc/>
    public void SetStandby()
    {
        if (CurrentSystemState)
        {
            CurrentSystemState = false;
            NotifyChange();
        }
    }

    /// <inheritdoc/>
    public void SetAutoShutdownTime(int hour, int minute)
    {
        if (hour > 23 || hour < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(hour), hour, "hour must be in the range 0-23.");
        }

        if (minute > 59 || minute < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minute), minute, "minute must be in the range 0-59.");
        }

        Logger.Notice(
            LogServiceTypes.Application,
            LogDeviceTypes.NotApplicable,
            "SystemPower",
            $"Setting shutdown time to {hour}:{minute}.");

        _autoOffTime = DateTime.Today.AddHours(hour).AddMinutes(minute);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Standard disposing pattern.
    /// </summary>
    /// <param name="disposing">Disposing flag.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (_disposed) return;
        if (disposing)
        {
            _autoOffTimer.Dispose();
        }

        _disposed = true;
    }

    private void AutoOffTimer_Elapsed(object? sender)
    {
        if (!AutoShutdownEnabled) return;
        var now = DateTime.Now;
        if (now.Hour == _autoOffTime.Hour && now.Minute == _autoOffTime.Minute)
        {
            SetStandby();
        }

        _autoOffTimer.Reset(_TimerInterval);
    }

    private void NotifyChange()
    {
        var temp = SystemStateChanged;
        temp?.Invoke(this, EventArgs.Empty);
    }
}
