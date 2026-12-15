using CommunityToolkit.Mvvm.Messaging.Messages;

namespace Myonic.Services;

[Flags]
public enum DataChangeKind
{
    None = 0,
    Workouts = 1,
    Programs = 2,
    Schedule = 4,
    All = Workouts | Programs | Schedule
}

public sealed class DataChangedMessage(DataChangeKind value) : ValueChangedMessage<DataChangeKind>(value);

public sealed class AppResumedMessage;
