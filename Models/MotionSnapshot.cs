namespace RecipePhotoApp.Models;

public readonly record struct AxisSnapshot(
	short Id,
	string Name,
	double CommandPositionMm,
	double FeedbackPositionMm,
	bool FeedbackValid,
	bool ServoOn,
	bool Alarm,
	bool EmergencyStop,
	bool PositiveLimit,
	bool NegativeLimit,
	bool Origin,
	bool HomeDone,
	bool Busy);

public sealed record MotionSnapshot(
	DateTime DateTimeUtc,
	bool Connected,
	bool Valid,
	bool Di0,
	IReadOnlyList<AxisSnapshot> Axes,
	string Message,
	int AxisCount = 0)
{
	public static MotionSnapshot Empty(string message = "未连接") =>
		new(DateTime.MinValue, false, false, false, Array.Empty<AxisSnapshot>(), message);
}

public enum WorkflowRunState
{
	Stopped,
	Running,
	Faulted,
}

public sealed record WorkflowSnapshot(
	WorkflowRunState RunState,
	int StepIndex,
	bool AwaitingVerdict,
	bool HasSecondaryPhoto,
	string Message,
	bool AwaitingRetry,
	long RetrySerial,
	int CompletedCycles);

public sealed record AxisSafetySnapshot(
	short Id,
	string Name,
	double CommandPositionMm,
	double CheckPositionMm,
	double TargetMm,
	double ErrorMm,
	double ToleranceMm,
	bool InPosition,
	bool Busy,
	bool ServoOn,
	bool Alarm,
	bool EmergencyStop,
	bool PositiveLimit,
	bool NegativeLimit,
	bool Origin,
	bool HomeDone);

public sealed record SafetySnapshot(
	DateTime DateTimeUtc,
	bool Connected,
	bool Valid,
	bool IsHealthy,
	bool AllAxesInPosition,
	bool AllServosOn,
	bool PositionSupervisionArmed,
	bool Di0,
	long PollAgeMs,
	string Summary,
	IReadOnlyList<AxisSafetySnapshot> Axes);
