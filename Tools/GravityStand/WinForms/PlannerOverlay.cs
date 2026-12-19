using System.Collections.Generic;

namespace GravityStand.Win
{
    /// <summary>One maneuver point of the planner draft, projected on the main ecliptic map (AU).</summary>
    internal sealed class PlannerRouteNode
    {
        public int Number;
        public string RoleLabel = "";
        public string MapLabel = "";
        public string Label = "";
        public double Time;
        public double XAu, YAu;
        public double DvMps;
        public double SpeedBeforeMps, SpeedAfterMps;
        public string FrameName = "";
        public double FlybyAltitudeM = double.NaN;
        public string[] TooltipLines;
        public bool IsFlyby;
        public bool IsDeparture;
        public bool IsCapture;
        public bool IsArrival;
    }

    /// <summary>Planner draft trajectory and maneuver nodes for the main map (world/ecliptic coordinates, AU).</summary>
    internal sealed class PlannerRouteOverlay
    {
        public bool Valid;
        public string Title = "";
        public string Subtitle = "";
        public string Warning = "";
        public readonly List<double> Times = new List<double>();
        public readonly List<double> XAu = new List<double>();
        public readonly List<double> YAu = new List<double>();
        public readonly List<PlannerRouteNode> Nodes = new List<PlannerRouteNode>();
        public double DepartTime, ArriveTime;
    }
}
