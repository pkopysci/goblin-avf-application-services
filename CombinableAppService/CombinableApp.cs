using Crestron.SimplSharpPro;
using GoblinApplication;
using GoblinApplication.Base;
using goblin_tools.GenericEventArgs;
using goblin_tools.Logging;
using goblin_tools.Logging.LoggingTypes;
using GoblinDomain;
using GoblinHardware;

namespace CombinableAppService;

public class CombinableApp : ApplicationService, ICombinableApplicationService
{
    private const string RoomIdPattern = @"rid:(?<id>.*)";
    private CombinableSystemPowerApp? _primaryRoom;
    private readonly List<CombinableSystemPowerApp> _dependentRooms = [];

    public event EventHandler? CombinableStateChanged;
    public event EventHandler<GenericSingleEventArgs<string>>? CombinableRoomUseStateChanged;

    public bool IsCombined { get; private set; }

    public override void Initialize(
        IInfrastructureService hwService,
        IDomainService domain,
        CrestronControlSystem parent)
    {
        base.Initialize(hwService, domain, parent);

        // Get specific rooms from Domain.RoomInfo.Tags[] and set states.
        _primaryRoom?.Dispose();
        _primaryRoom = null;
        if (!TryCreatePrimaryRoom()) return;

        foreach (var room in _dependentRooms)
        {
            room.Dispose();
        }
        _dependentRooms.Clear();

        List<string> roomIdTags = [.. Domain.RoomInfo.Tags.Where(x => x.Contains("did:"))];
        foreach (string roomTag in roomIdTags)
        {
            try
            {
                string[] group = roomTag.Split(':');

                Logger.Debug(
                    LogServiceTypes.Application,
                    LogDeviceTypes.NotApplicable,
                    nameof(CombinableApp),
                    $"{nameof(Initialize)}() - Creating dependent room with id {group[1]}"
                );

                var roomState = new CombinableSystemPowerApp() { Id = group[1] };
                roomState.SystemStateChanged += RoomUseChanged;
                _dependentRooms.Add(roomState);
            }
            catch (Exception e)
            {
                Logger.Error(
                    LogServiceTypes.Application,
                    LogDeviceTypes.NotApplicable,
                    nameof(CombinableAppService),
                    $"{nameof(Initialize)}() - Failed to create a room power state from taq {roomTag}: {e}"
                );
            }
        }
    }

    public override void SetActive()
    {
        _primaryRoom?.SetActive();
        foreach (var room in _dependentRooms)
        {
            room.SetActive();
        }
    }

    public override void SetStandby()
    {
        if (IsCombined)
        {
            SetSeparated();
        }

        _primaryRoom?.SetStandby();
        foreach (var room in _dependentRooms)
        {
            room.SetStandby();
        }
    }

    public override void AutoShutdownEnable()
    {
        _primaryRoom?.AutoShutdownEnable();
        foreach (var room in _dependentRooms)
        {
            room.AutoShutdownEnable();
        }
    }

    public override void AutoShutdownDisable()
    {
        _primaryRoom?.AutoShutdownDisable();
        foreach (var room in _dependentRooms)
        {
            room.AutoShutdownDisable();
        }
    }

    public override void SetAutoShutdownTime(int hour, int minute)
    {
        _primaryRoom?.SetAutoShutdownTime(hour, minute);
        foreach (var room in _dependentRooms)
        {
            room.SetAutoShutdownTime(hour, minute);
        }
    }

    public void SetCombined()
    {
        Logger.Debug(
            LogServiceTypes.Application,
            LogDeviceTypes.NotApplicable,
            nameof(CombinableApp),
            $"{nameof(SetCombined)}()"
        );

        if (IsCombined) return;
        if (!_primaryRoom?.CurrentSystemState ?? false)
        {
            _primaryRoom?.SetActive();
        }

        SetDependentRoomsCombined();

        foreach (var dsp in HwService.Dsps.GetAllDevices())
        {
            dsp.RecallAudioPreset("combine");
        }

        IsCombined = true;
        CombinableStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetSeparated()
    {
        Logger.Debug(
            LogServiceTypes.Application,
            LogDeviceTypes.NotApplicable,
            nameof(CombinableApp),
            $"{nameof(SetSeparated)}()"
        );

        if (!IsCombined) return;

        foreach (var dsp in HwService.Dsps.GetAllDevices())
        {
            dsp.RecallAudioPreset("separate");
        }

        foreach (var output in RoutingControl.GetAllAvDestinations())
        {
            RouteDefaultSource(output);
        }

        IsCombined = false;
        CombinableStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetActiveByRoomId(string roomId)
    {
        bool isPrimaryTarget = _primaryRoom?.Id.Equals(roomId) ?? false;
        if (isPrimaryTarget)
        {
            _primaryRoom?.SetActive();
        }
        else
        {
            foreach (var room in _dependentRooms)
            {
                if (room.Id.Equals(roomId))
                {
                    room.SetActive();
                    break;
                }
            }
        }
    }

    public void SetStandbyByRoomId(string roomId)
    {
        bool isPrimaryTarget = _primaryRoom?.Id.Equals(roomId) ?? false;
        if (IsCombined)
        {
            SetStandby();
            return;
        }

        if (isPrimaryTarget)
        {
            _primaryRoom?.SetStandby();
        }
        else
        {
            foreach (var room in _dependentRooms)
            {
                if (room.Id.Equals(roomId))
                {
                    room.SetStandby();
                    break;
                }
            }
        }
    }

    public bool GetCombinableRoomUseState(string roomId)
    {
        if (_primaryRoom?.Id.Equals(roomId) ?? false)
        {
            return _primaryRoom.CurrentSystemState;
        }

        foreach (var room in _dependentRooms)
        {
            if (room.Id.Equals(roomId))
            {
                return room.CurrentSystemState;
            }
        }

        Logger.Error(
            LogServiceTypes.Application,
            LogDeviceTypes.NotApplicable,
            nameof(CombinableApp),
            $"{nameof(GetCombinableRoomUseState)}() - No room with id {roomId}"
        );

        return false;
    }

    private bool TryCreatePrimaryRoom()
    {
        var primaryTag = Domain.RoomInfo.Tags.FirstOrDefault(x => x.Contains("pid:"));
        if (string.IsNullOrEmpty(primaryTag))
        {
            Logger.Error(
                LogServiceTypes.Application,
                LogDeviceTypes.NotApplicable,
                nameof(CombinableApp),
                $"{nameof(Initialize)}() - no RoomInfo tag with a primary ID keyword found."
            );

            return false;
        }

        try
        {
            string[] tagElements = primaryTag.Split(':');

            Logger.Debug(
                    LogServiceTypes.Application,
                    LogDeviceTypes.NotApplicable,
                    nameof(CombinableApp),
                    $"{nameof(TryCreatePrimaryRoom)}() - Creating dependent room with id {tagElements[1]}"
                );

            _primaryRoom = new() { Id = tagElements[1] };
            _primaryRoom.SystemStateChanged += RoomUseChanged;
            Disposables.Add(_primaryRoom);
        }
        catch (Exception e)
        {
            Logger.Error(
                LogServiceTypes.Application,
                LogDeviceTypes.NotApplicable,
                nameof(CombinableAppService),
                $"{nameof(TryCreatePrimaryRoom)}() - Failed to create a room power state from taq {primaryTag}: {e}"
            );

            return false;
        }


        return true;
    }

    private void RoomUseChanged(object? sender, EventArgs e)
    {
        if (sender is not CombinableSystemPowerApp sysPowerApp) return;

        Logger.Debug(
            LogServiceTypes.Application,
            LogDeviceTypes.NotApplicable,
            nameof(CombinableApp),
            $"Room use state changed. Room: {sysPowerApp.Id}, new state: {sysPowerApp.CurrentSystemState}"
        );

        CombinableRoomUseStateChanged?.Invoke(this, new(sysPowerApp.Id));
        if (IsCombined)
        {
            foreach (var display in DisplayControl.GetAllDisplayInfo())
            {
                DisplayControl.SetDisplayPower(display.Id, sysPowerApp.CurrentSystemState);
            }
        }
        else
        {
            var localDisplays = DisplayControl
            .GetAllDisplayInfo()
            .Where(display => display.Tags.Contains($"rid:{sysPowerApp.Id}"));

            foreach (var display in localDisplays)
            {
                DisplayControl.SetDisplayPower(display.Id, sysPowerApp.CurrentSystemState);
            }
        }
    }

    private void SetDependentRoomsCombined()
    {
        foreach (var room in _dependentRooms)
        {
            if (!room.CurrentSystemState)
            {
                room.SetActive();
            }

            // route combined source
            string vidIoTag = $"rid:{room.Id}";
            var input = GetAllAvSources().FirstOrDefault(x => x.Tags.Contains(vidIoTag) && x.Tags.Contains("combined"));
            if (input == null)
            {
                Logger.Error(
                    LogServiceTypes.Application,
                    LogDeviceTypes.NotApplicable,
                    nameof(CombinableApp),
                    $"{nameof(SetDependentRoomsCombined)}() - No input found with tag 'combinable' that matches room tag {vidIoTag}"
                );

                continue;
            }

            var output = GetAllAvDestinations().FirstOrDefault(x => x.Tags.Contains(vidIoTag));
            if (output == null)
            {
                Logger.Error(
                    LogServiceTypes.Application,
                    LogDeviceTypes.NotApplicable,
                    nameof(CombinableApp),
                    $"{nameof(SetDependentRoomsCombined)}() - No output found with tag that matches room tag {vidIoTag}"
                );

                continue;
            }

            MakeRoute(input.Id, output.Id);
        }
    }

    private void RouteDefaultSource(InfoContainer output)
    {
        var srcTag = output.Tags.FirstOrDefault(t => t.Contains("startup-"));
        if (string.IsNullOrEmpty(srcTag))
        {
            RoutingControl.MakeRoute(Domain.RoutingInfo.StartupSource, output.Id);
        }
        else
        {
            string srcId = srcTag.Split("-")[1];
            RoutingControl.MakeRoute(srcId, output.Id);
        }
    }
}
