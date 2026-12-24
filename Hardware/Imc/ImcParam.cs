using System;

namespace imcpkg
{
    /// <summary>
    /// 研为 iMC 参数地址与数据格式换算（摘自厂商 ParamDef_C#.cs 的必要部分）。
    /// 数据格式：S16.16 = 高 16 位整数部分 + 低 16 位小数部分，实际值 = 原始值 / 2^16。
    /// 参数地址 Loc 指 iMC 参数表的参数地址，前导 A/G 表示轴参数/全局参数。
    /// </summary>
    public static class ImcParam
    {
        // 点到点运动（MCS）
        public const short mcsvelLoc = 4;        // A S16.16 当前规划速度（脉冲/ms）
        public const short mcstgvelLoc = 6;      // A S16.16 目标速度（脉冲/ms）
        public const short mcsposLoc = 10;       // A S32 主坐标系规划位置（脉冲）
        public const short mcstgposLoc = 12;     // A S32    目标位置（脉冲）
        public const short mcsmaxvelLoc = 16;    // A S16.16 最大速度（脉冲/ms）
        public const short mcsaccelLoc = 18;     // A S16.16 加速度（脉冲/ms²）
        public const short mcsdecelLoc = 20;     // A S16.16 减速度（脉冲/ms²）
        public const short mcsgoLoc = 23;        // A F16    写 0xFFFF 启动，写 0 取消
        public const short mcsmovingLoc = 25;    // A F16    规划运动中

        // 编码器反馈 / 规划位置
        public const short encpLoc = 78;         // A S32 编码器反馈位置（脉冲）
        public const short curposLoc = 225;      // A S32 指令位置（脉冲）
        public const short curvelLoc = 227;      // A S16.16 当前速度（脉冲/ms）

        // 轴状态与错误
        public const short errorLoc = 130;       // A R16 错误寄存器（bit0 PLIM/bit1 NLIM/bit4 STOP/bit6 ALM/bit7 POSERRLIM/bit9 TGPOSOV）
        public const short psoftlimLoc = 139;    // A S32 正软限位（脉冲）
        public const short nsoftlimLoc = 141;    // A S32 负软限位（脉冲）
        public const short lowvelLoc = 147;      // A S16.16 回零低速
        public const short highvelLoc = 149;     // A S16.16 回零高速
        public const short homeseqLoc = 151;     // A R16 回零序列
        public const short gohomeLoc = 152;      // A F16 写 0xFFFF 启动回零
        public const short homedLoc = 154;       // A F16 回零完成

        // 运动状态
        public const short runLoc = 128;         // A F16    运行该轴（-1/0xFFFF）
        public const short movingLoc = 218;      // A F16 规划运动/平滑输出未完成
        public const short motionLoc = 219;      // A F16 规划运动未完成

        // 轴 IO（使能、功能输入）
        public const short enaLoc = 550;         // A F16 伺服使能（0/0xFFFF）
        public const short aioLoc = 562;         // A R16 功能输入：bit0 +LIM/bit1 -LIM/bit2 ORG/bit3 PRO/bit4 ALM/bit5 INP
        public const short aiolatLoc = 682;      // A R16 功能输入锁存
        public const short gout1Loc = 560;       // G R16 全局输出 1..16
        public const short gout2Loc = 561;       // G R16 全局输出 17..32
        public const short gout3Loc = 555;       // G R16 全局输出 33..48
        public const short gin1Loc = 706;        // G R16 全局输入 1..16
        public const short gin2Loc = 707;        // G R16 全局输入 17..32

        // 急停 / 暂停 / 版本
        public const short emstopLoc = 500;      // G F16 写 0x10 全部轴急停
        public const short hpauseLoc = 501;      // G F16 全部轴暂停
        public const short fwversionLoc = 511;   // G U16 固件版本
        public const short naxisLoc = 634;       // G U16 轴数
        public const short hwversionLoc = 635;   // G U16 型号（iMC3042E = 0x3042）

        /// <summary>S16.16 原始值 → double</summary>
        public static double FromS1616(int raw)
        {
            return raw / 65536.0;
        }

        /// <summary>double → S16.16 原始值（四舍五入）</summary>
        public static int ToS1616(double value)
        {
            return (int)Math.Round(value * 65536.0);
        }

        /// <summary>钳位到 S16.16 可表示的正速度/加速度范围</summary>
        public static double ClampS1616(double value)
        {
            if (double.IsNaN(value) || value < 0.001) return 0.001;
            if (value > 32767.0) return 32767.0;
            return value;
        }
    }
}
