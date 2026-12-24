using RecipePhotoApp.Models;

namespace RecipePhotoApp.Services.Motion;

/// <summary>运动卡后端抽象：研为 iMC3042E 实现。</summary>
public interface IMotionBackend : IDisposable
{
	bool IsConnected { get; }
	bool Connect(out string error);
	void Disconnect();
	MotionSnapshot Poll();
	bool MoveAbsolute(AxisConfig axis, double targetMm, double speedMmPerSec, out string error);
	bool StartJog(short axisId, int direction, double startVelPulsePerMs, double targetVelPulsePerMs,
		double accPulsePerMs2, out string error);
	bool StopJog(short axisId, out string error);
	bool EnableAll(out string error);
	void ClearAlarms(out string error);
	void StopAll();
}
