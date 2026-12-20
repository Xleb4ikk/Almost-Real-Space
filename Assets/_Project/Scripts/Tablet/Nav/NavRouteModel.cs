using System;
using System.Collections.Generic;
using Galilego.Core;
using Galilego.Planning;

namespace Galilego.Tablet
{
    /// <summary>Role of a point on the route shown by the tablet's route window.</summary>
    public enum NavRouteNodeRole { Departure = 0, Correction = 1, Flyby = 2, Capture = 3, Arrival = 4 }

    /// <summary>One labeled point of the flight: a burn node (or the arrival point when there is no capture burn).</summary>
    public sealed class NavRouteNode
    {
        public NavRouteNodeRole Role;
        public int Number = 1;                 // 1-based, matches the badge drawn on the plot
        public int FrameBody = -1;             // body whose velocity is quoted
        public string FrameName = "?";
        public string Label = "";

        public double Time;                    // universe seconds
        public double SinceDepartS;            // seconds from the departure burn
        public Vector3d RelPos;                // relative to the route's central body
        public Vector3d DvWorld = Vector3d.Zero;
        public double DvMps;
        public double BurnS;
        public double SpeedBeforeMps;
        public double SpeedAfterMps;
        public double DistanceM;               // from the central body

        /// <summary>Periapsis altitude of the flyby (m) for a flyby node; NaN otherwise.</summary>
        public double FlybyPeriapsisM = double.NaN;
    }

    /// <summary>One trajectory sample, relative to the route's central body.</summary>
    public struct NavRouteSample
    {
        public double Time;
        public Vector3d RelPos;
        public Vector3d RelVel;

        public NavRouteSample(double time, Vector3d relPos, Vector3d relVel)
        {
            Time = time;
            RelPos = relPos;
            RelVel = relVel;
        }
    }

    /// <summary>A body drawn in the system diagram: its full orbit and its moving position over the flight.</summary>
    public sealed class NavRouteBody
    {
        public int Index = -1;
        public string Name = "?";
        public bool IsParent;
        public bool IsFrom;
        public bool IsVia;
        public bool IsTo;

        /// <summary>One complete orbit around the central body, relative to it (empty for the parent).</summary>
        public readonly List<Vector3d> Orbit = new List<Vector3d>();

        public readonly List<double> TrackTimes = new List<double>();
        public readonly List<Vector3d> Track = new List<Vector3d>();

        public Vector3d Interpolate(double time)
        {
            int n = TrackTimes.Count;
            if (n == 0) { return Vector3d.Zero; }
            if (n == 1 || time <= TrackTimes[0]) { return Track[0]; }
            if (time >= TrackTimes[n - 1]) { return Track[n - 1]; }

            int lo = 0, hi = n - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (TrackTimes[mid] <= time) { lo = mid; }
                else { hi = mid; }
            }

            double span = TrackTimes[hi] - TrackTimes[lo];
            double f = span > 1e-9d ? (time - TrackTimes[lo]) / span : 0d;
            return Track[lo] + ((Track[hi] - Track[lo]) * f);
        }
    }

    /// <summary>
    /// The route window's data: a top-down diagram of the bodies involved in the flight, the craft path
    /// (sampled with the planner's own n-body propagator), and the burn points. Pure data, no Unity:
    /// the window draws it and the station rebuilds it when the planner's solution changes.
    /// </summary>
    public sealed class NavRouteModel
    {
        /// <summary>True when there is a path to show; Note explains the empty state otherwise.</summary>
        public bool Valid;
        public string Note = "";
        /// <summary>Non-empty when the path was drawn with a degraded model (e.g. two-body fallback).</summary>
        public string Warning = "";

        public int FromBody = -1, ViaBody = -1, ToBody = -1, ParentBody = -1;
        /// <summary>Все промежуточные тела по порядку обхода (для многократного гравманёвра); ViaBody — первое из них.</summary>
        public readonly List<int> ViaBodies = new List<int>();
        public double DepartTime, ArriveTime;
        public double FlightSeconds;

        /// <summary>Scrub range: from one minute after departure to arrival (the whole flight is shorter in a pinch).</summary>
        public double ScrubMax { get { return FlightSeconds; } }
        public double ScrubMin { get { return Math.Min(60d, Math.Max(0d, FlightSeconds)); } }

        /// <summary>Drawing basis: the system's plane, projected with x = dot(pos, Right), y = dot(pos, Up).</summary>
        public Vector3d Right = new Vector3d(1d, 0d, 0d);
        public Vector3d Up = new Vector3d(0d, 1d, 0d);

        public readonly List<NavRouteNode> Nodes = new List<NavRouteNode>();
        public readonly List<NavRouteBody> Bodies = new List<NavRouteBody>();
        public readonly List<NavRouteSample> Path = new List<NavRouteSample>();

        public static NavRouteModel Empty(string note)
        {
            return new NavRouteModel { Valid = false, Note = note ?? "" };
        }

        public NavRouteBody FindBody(int index)
        {
            for (int i = 0; i < Bodies.Count; i++)
            {
                if (Bodies[i].Index == index) { return Bodies[i]; }
            }

            return null;
        }

        public void Project(Vector3d rel, out double x, out double y)
        {
            x = Vector3d.Dot(rel, Right);
            y = Vector3d.Dot(rel, Up);
        }

        /// <summary>Position and velocity relative to the central body at a route time, linearly between samples.</summary>
        public bool TrySample(double time, out Vector3d position, out Vector3d velocity)
        {
            position = velocity = Vector3d.Zero;
            int n = Path.Count;
            if (n == 0) { return false; }
            if (n == 1 || time <= Path[0].Time)
            {
                position = Path[0].RelPos; velocity = Path[0].RelVel; return true;
            }

            if (time >= Path[n - 1].Time)
            {
                position = Path[n - 1].RelPos; velocity = Path[n - 1].RelVel; return true;
            }

            int lo = 0, hi = n - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (Path[mid].Time <= time) { lo = mid; }
                else { hi = mid; }
            }

            double span = Path[hi].Time - Path[lo].Time;
            double f = span > 1e-9d ? (time - Path[lo].Time) / span : 0d;
            position = Path[lo].RelPos + ((Path[hi].RelPos - Path[lo].RelPos) * f);
            velocity = Path[lo].RelVel + ((Path[hi].RelVel - Path[lo].RelVel) * f);
            return true;
        }

        /// <summary>Index of the last path sample at or before <paramref name="time"/> (0 when before the path).</summary>
        public int PathIndexAt(double time)
        {
            int n = Path.Count;
            if (n == 0) { return -1; }
            if (time <= Path[0].Time) { return 0; }
            if (time >= Path[n - 1].Time) { return n - 1; }
            int lo = 0, hi = n - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (Path[mid].Time <= time) { lo = mid; }
                else { hi = mid; }
            }

            return lo;
        }
    }

    /// <summary>
    /// Builds a <see cref="NavRouteModel"/> from the planner's draft. The path is sampled with the planner's
    /// n-body propagator (the same physics as the flight and the map), so a gravity assist is visible as the
    /// actual curved departure from the flyby body. If no propagator is supplied, each leg falls back to a
    /// two-body arc around the common parent.
    /// </summary>
    public static class NavRouteBuilder
    {
        private const double Day = 86400d;
        private const double G0 = 9.80665d;
        private const int PathBudget = 320;
        private const int OrbitSamples = 160;
        private const int TrackSamples = 256;

        public static NavRouteModel Build(IPlannerWorld world, IPlannerPropagator prop, PlanDraft draft,
            PlannerSettings settings, int fromBody, double massKg, double thrustN, double ispS)
        {
            if (world == null) { return NavRouteModel.Empty("Мир планировщика недоступен."); }
            if (draft == null || draft.Impulses == null || draft.Impulses.Count == 0)
            {
                return NavRouteModel.Empty("План не построен. Откройте «Планировщик», найдите окно перелёта и постройте план — здесь появится схема полёта.");
            }

            if (settings == null) { return NavRouteModel.Empty("Настройки планировщика недоступны."); }
            if (fromBody < 0 || fromBody >= world.BodyCount) { return NavRouteModel.Empty("Не определено тело старта."); }
            if (settings.To < 0 || settings.To >= world.BodyCount) { return NavRouteModel.Empty("В планировщике не выбрана цель."); }
            if (settings.To == fromBody) { return NavRouteModel.Empty("Цель совпадает с телом старта."); }

            int parent = world.ParentOf(fromBody);
            if (parent < 0) { return NavRouteModel.Empty("У тела старта нет родителя: схема системы не строится."); }
            if (world.ParentOf(settings.To) != parent)
            {
                return NavRouteModel.Empty("Старт и цель обращаются вокруг разных тел: общая схема не строится.");
            }

            bool routeMode = settings.Mode != PlannerMode.Transfer;
            var vias = new List<int>();
            if (routeMode)
            {
                // Ручной маршрут берёт список пролётов из настроек; в авто-режиме список пуст —
                // выбранную последовательность даёт сам черновик (импульсы в перицентрах пролётов).
                if (settings.Mode == PlannerMode.Flyby)
                {
                    if (settings.Vias != null) { for (int i = 0; i < settings.Vias.Count; i++) { if (settings.Vias[i] >= 0) { vias.Add(settings.Vias[i]); } } }
                    if (vias.Count == 0 && settings.Via >= 0) { vias.Add(settings.Via); }
                }

                if (vias.Count == 0 && draft.Impulses != null)
                {
                    for (int i = 0; i < draft.Impulses.Count; i++)
                    {
                        PlannedImpulse imp = draft.Impulses[i];
                        if (imp.Role == ImpulseRole.FlybyBurn && imp.FrameBody >= 0) { vias.Add(imp.FrameBody); }
                    }
                }

                if (vias.Count == 0) { return NavRouteModel.Empty("В планировщике не выбрано тело гравитационного манёвра."); }
                for (int i = 0; i < vias.Count; i++)
                {
                    int v = vias[i];
                    if (v < 0 || v >= world.BodyCount || v == settings.To)
                    {
                        return NavRouteModel.Empty("В планировщике не выбрано тело гравитационного манёвра.");
                    }

                    if (world.ParentOf(v) != parent)
                    {
                        return NavRouteModel.Empty("Тело гравитационного манёвра обращается вокруг другого тела.");
                    }
                }
            }

            var impulses = new List<PlannedImpulse>();
            for (int i = 0; i < draft.Impulses.Count; i++)
            {
                if (draft.Impulses[i].Role != ImpulseRole.PrepOrbit) { impulses.Add(draft.Impulses[i]); }
            }

            impulses.Sort((a, b) => a.Time.CompareTo(b.Time));
            PlannedImpulse departure = default;
            bool hasDeparture = false;
            for (int i = 0; i < impulses.Count; i++)
            {
                if (impulses[i].Role == ImpulseRole.Departure)
                {
                    departure = impulses[i];
                    hasDeparture = true;
                    break;
                }
            }

            if (!hasDeparture) { return NavRouteModel.Empty("В плане нет отлёта."); }

            double depart = departure.Time;
            double arrive = draft.ArriveTime;
            if (!(arrive > depart)) { arrive = impulses[impulses.Count - 1].Time; }
            if (!(arrive > depart + 1d)) { return NavRouteModel.Empty("В плане нет времени прилёта."); }

            var model = new NavRouteModel
            {
                Valid = true,
                FromBody = fromBody, ToBody = settings.To,
                ViaBody = vias.Count > 0 ? vias[0] : -1,
                ParentBody = parent,
                DepartTime = depart, ArriveTime = arrive,
                FlightSeconds = arrive - depart,
            };
            if (vias.Count > 0) { model.ViaBodies.AddRange(vias); }

            if (draft.Preliminary)
            {
                model.Warning = "Ориентировочный план: уточните его перед отлётом.";
            }
            else if (!draft.Refined && !string.IsNullOrEmpty(draft.Note))
            {
                model.Warning = "План без n-body уточнения: дуги ориентировочные.";
            }

            // The drawing plane is the start body's orbital plane: a stable, system-level top-down view.
            if (TryRelativeState(world, fromBody, parent, depart, out Vector3d startRel, out Vector3d startVel)
                && startRel.SqrMagnitude > 0d)
            {
                Vector3d normal = Vector3d.Cross(startRel, startVel);
                if (normal.SqrMagnitude > 1e-12d * startRel.SqrMagnitude * Math.Max(1d, startVel.SqrMagnitude))
                {
                    normal = normal.Normalized;
                    model.Right = startRel.Normalized;
                    Vector3d up = Vector3d.Cross(normal, model.Right);
                    if (up.SqrMagnitude > 1e-12d) { model.Up = up.Normalized; }
                }
            }

            BuildBodies(model, world, depart, arrive);
            BuildPath(model, world, prop, draft, impulses, departure, massKg, thrustN, ispS);
            return model;
        }

        // ------------------------------------------------------------------ bodies

        private static void BuildBodies(NavRouteModel model, IPlannerWorld world, double depart, double arrive)
        {
            AddBody(model, world, model.ParentBody, depart, arrive, true, false, false, false);
            AddBody(model, world, model.FromBody, depart, arrive, false, true, false, false);
            if (model.ViaBodies.Count > 0)
            {
                for (int i = 0; i < model.ViaBodies.Count; i++)
                {
                    AddBody(model, world, model.ViaBodies[i], depart, arrive, false, false, true, false);
                }
            }
            else if (model.ViaBody >= 0)
            {
                AddBody(model, world, model.ViaBody, depart, arrive, false, false, true, false);
            }

            AddBody(model, world, model.ToBody, depart, arrive, false, false, false, true);
        }

        private static void AddBody(NavRouteModel model, IPlannerWorld world, int index,
            double depart, double arrive, bool isParent, bool isFrom, bool isVia, bool isTo)
        {
            if (index < 0 || model.FindBody(index) != null) { return; }
            var body = new NavRouteBody
            {
                Index = index,
                Name = BodyName(world, index),
                IsParent = isParent, IsFrom = isFrom, IsVia = isVia, IsTo = isTo,
            };

            if (!isParent)
            {
                double period = LocalPeriod(world, index, model.ParentBody, depart);
                if (double.IsFinite(period) && period > 1d)
                {
                    int n = OrbitSamples;
                    for (int i = 0; i <= n; i++)
                    {
                        double t = depart + (period * i / n);
                        if (TryRelativeState(world, index, model.ParentBody, t, out Vector3d rel, out _)) { body.Orbit.Add(rel); }
                    }
                }

                for (int i = 0; i <= TrackSamples; i++)
                {
                    double t = depart + ((arrive - depart) * i / TrackSamples);
                    if (TryRelativeState(world, index, model.ParentBody, t, out Vector3d rel, out _))
                    {
                        body.TrackTimes.Add(t);
                        body.Track.Add(rel);
                    }
                }
            }

            model.Bodies.Add(body);
        }

        /// <summary>Period of the body's local relative orbit, from its state (no element access in <see cref="IPlannerWorld"/>).</summary>
        private static double LocalPeriod(IPlannerWorld world, int body, int parent, double time)
        {
            if (!TryRelativeState(world, body, parent, time, out Vector3d r, out Vector3d v)) { return double.NaN; }
            double rn = r.Magnitude;
            if (!(rn > 0d)) { return double.NaN; }
            double mu = world.Mu(parent) + Math.Max(0d, world.Mu(body));
            if (!(mu > 0d)) { return double.NaN; }
            double invA = (2d / rn) - (v.SqrMagnitude / mu);
            if (!(invA > 0d)) { return double.NaN; }
            double a = 1d / invA;
            return 2d * Math.PI * Math.Sqrt(a * a * a / mu);
        }

        // ------------------------------------------------------------------ path

        private static void BuildPath(NavRouteModel model, IPlannerWorld world, IPlannerPropagator prop,
            PlanDraft draft, List<PlannedImpulse> impulses, PlannedImpulse departure, double massKg, double thrustN, double ispS)
        {
            var route = new List<PlannedImpulse>();
            for (int i = 0; i < impulses.Count; i++)
            {
                PlannedImpulse imp = impulses[i];
                if (imp.Time < departure.Time - 1d || imp.Time > model.ArriveTime + 1d) { continue; }
                route.Add(imp);
            }

            double[] burns = BurnTimes(impulses, massKg, thrustN, ispS);
            double flybyAltitudeLegacy = double.NaN;
            if (model.ViaBody >= 0 && draft.FlybyPeriapsisRadius > 0d)
            {
                flybyAltitudeLegacy = Math.Max(0d, draft.FlybyPeriapsisRadius - world.Radius(model.ViaBody));
            }

            // Start just after the departure impulse, and put the departure itself on the path so the
            // scrub head never begins at the first sampled point of the first leg.
            Vector3d statePos = departure.WorldPos;
            Vector3d stateVel = departure.WorldVel + departure.DvWorld;
            double segStart = departure.Time;
            // Patched-only plan (prop == null): the departure/flyby impulse state is a local-hyperbola
            // periapsis state (speed includes the planet's potential well). Propagating it as a
            // Sun-only two-body orbit gives the craft the planet's escape energy for free and the
            // drawn arc shoots off wildly, then jumps back at the next correction. The next
            // correction impulse lies on the true heliocentric Lambert arc, so reconstruct the
            // segment start state from it by backward two-body propagation.
            if (prop == null && route.Count > 1
                && TryPatchedStartState(world, model.ParentBody, route, 1, segStart, route[1].Time, out Vector3d depStartPos, out Vector3d depStartVel))
            {
                statePos = depStartPos;
                stateVel = depStartVel;
            }

            if (TryRelativeState(world, model.ParentBody, segStart, statePos, stateVel, out Vector3d startRel, out Vector3d startVel))
            {
                model.Path.Add(new NavRouteSample(segStart, startRel, startVel));
            }

            AddNode(model, world, departure, BurnFor(impulses, burns, departure), model.Nodes.Count + 1, double.NaN);
            double lastNodeTime = departure.Time;
            int flybyOrdinal = 0;
            PlannedImpulse previous = departure;

            for (int i = 1; i < route.Count; i++)
            {
                PlannedImpulse next = route[i];
                if (prop == null && (previous.Role == ImpulseRole.Departure || previous.Role == ImpulseRole.FlybyBurn)
                    && TryPatchedStartState(world, model.ParentBody, route, i, segStart, next.Time, out Vector3d patchedStartPos, out Vector3d patchedStartVel))
                {
                    statePos = patchedStartPos;
                    stateVel = patchedStartVel;
                }

                double dt = next.Time - segStart;
                if (dt > 0.5d)
                {
                    int count = Math.Max(4, Math.Min(120, (int)Math.Round(PathBudget * dt / model.FlightSeconds)));
                    SampleSegment(model, world, prop, segStart, statePos, stateVel, next.Time, count, out _, out _);
                }

                AppendPathPoint(model, world, next.Time, next.WorldPos, next.WorldVel + next.DvWorld, true);
                double flybyAltitude = double.NaN;
                if (next.Role == ImpulseRole.FlybyBurn)
                {
                    if (draft.FlybyPeriapsisRadii != null && flybyOrdinal < draft.FlybyPeriapsisRadii.Length && draft.FlybyPeriapsisRadii[flybyOrdinal] > 0d)
                    {
                        flybyAltitude = Math.Max(0d, draft.FlybyPeriapsisRadii[flybyOrdinal] - world.Radius(next.FrameBody));
                    }
                    else if (double.IsFinite(flybyAltitudeLegacy))
                    {
                        flybyAltitude = flybyAltitudeLegacy;
                    }

                    flybyOrdinal++;
                }

                AddNode(model, world, next, BurnFor(impulses, burns, next), model.Nodes.Count + 1, flybyAltitude);
                lastNodeTime = next.Time;

                statePos = next.WorldPos;
                stateVel = next.WorldVel + next.DvWorld;
                segStart = next.Time;
                previous = next;
            }

            // No capture (or the last burn is earlier than arrival): the flight still ends at the arrival epoch.
            if (model.ArriveTime > lastNodeTime + 0.5d)
            {
                double dt = model.ArriveTime - lastNodeTime;
                int count = Math.Max(4, Math.Min(120, (int)Math.Round(PathBudget * dt / model.FlightSeconds)));
                bool ok = SampleSegment(model, world, prop, segStart, statePos, stateVel, model.ArriveTime, count,
                    out Vector3d endPos, out Vector3d endVel);
                if (!ok)
                {
                    model.Warning = "Последняя дуга не построена: показано начало.";
                }
                else
                {
                    AppendPathPoint(model, world, model.ArriveTime, endPos, endVel, false);
                }

                if (model.TrySample(model.ArriveTime, out Vector3d samplePos, out _))
                {
                    int toBody = model.ToBody;
                    // TrySample returns a position already relative to the common parent.
                    Vector3d toRel = samplePos;
                    double speed = SpeedRelativeToBody(world, toBody, model.ArriveTime, endVel);
                    model.Nodes.Add(new NavRouteNode
                    {
                        Role = NavRouteNodeRole.Arrival, Number = model.Nodes.Count + 1, FrameBody = toBody,
                        FrameName = BodyName(world, toBody), Label = "ПРИБЫТИЕ",
                        Time = model.ArriveTime, SinceDepartS = model.ArriveTime - model.DepartTime,
                        RelPos = toRel, BurnS = 0d, SpeedBeforeMps = speed, SpeedAfterMps = speed,
                        DvMps = 0d, DistanceM = toRel.Magnitude,
                    });
                }
            }

            if (model.Path.Count < 2)
            {
                model.Valid = false;
                model.Note = "Траектория не построена: распространение не дало ни одной дуги.";
            }
        }

        private static void AppendPathPoint(NavRouteModel model, IPlannerWorld world, double time,
            Vector3d worldPos, Vector3d worldVel, bool replaceLast)
        {
            if (!TryRelativeState(world, model.ParentBody, time, worldPos, worldVel, out Vector3d relPos, out Vector3d relVel))
            {
                return;
            }

            if (replaceLast && model.Path.Count > 0 && model.Path[model.Path.Count - 1].Time >= time - 1e-6d)
            {
                NavRouteSample last = model.Path[model.Path.Count - 1];
                last.Time = time;
                last.RelPos = relPos;
                last.RelVel = relVel;
                model.Path[model.Path.Count - 1] = last;
                return;
            }

            model.Path.Add(new NavRouteSample(time, relPos, relVel));
        }

        private static double BurnFor(List<PlannedImpulse> impulses, double[] burns, PlannedImpulse impulse)
        {
            for (int i = 0; i < impulses.Count; i++)
            {
                if (impulses[i].Time == impulse.Time && impulses[i].Role == impulse.Role) { return burns[i]; }
            }

            return 0d;
        }

        /// <summary>Samples [t0, t1] from a world state, relative to the parent. Returns the end state and false when the leg broke.</summary>
        private static bool SampleSegment(NavRouteModel model, IPlannerWorld world, IPlannerPropagator prop,
            double t0, Vector3d worldPos, Vector3d worldVel, double t1, int count,
            out Vector3d endPos, out Vector3d endVel)
        {
            endPos = worldPos;
            endVel = worldVel;
            double previous = t0;
            for (int i = 1; i <= count; i++)
            {
                double t = t0 + ((t1 - t0) * i / count);
                if (!TryAdvance(world, prop, model.ParentBody, previous, worldPos, worldVel, t, out Vector3d p, out Vector3d v))
                {
                    model.Warning = "Дуга прервана: распространение не сошлось на " + t.ToString("F0") + " с.";
                    endPos = worldPos;
                    endVel = worldVel;
                    return false;
                }

                if (TryRelativeState(world, model.ParentBody, t, p, v, out Vector3d relPos, out Vector3d relVel))
                {
                    model.Path.Add(new NavRouteSample(t, relPos, relVel));
                }

                previous = t;
                worldPos = p;
                worldVel = v;
            }

            endPos = worldPos;
            endVel = worldVel;
            return true;
        }

        /// <summary>
        /// Start state of a patched-only segment that begins at a departure or flyby impulse:
        /// the next correction impulse is on the same heliocentric Lambert arc, so two-body
        /// back-propagation from it recovers the true arc state at the segment start (body
        /// centre) without the local hyperbola's periapsis excess speed.
        /// </summary>
        private static bool TryPatchedStartState(IPlannerWorld world, int parent, List<PlannedImpulse> route,
            int fromIndex, double segStart, double maxTime, out Vector3d pos, out Vector3d vel)
        {
            pos = vel = Vector3d.Zero;
            for (int j = Math.Max(1, fromIndex); j < route.Count; j++)
            {
                PlannedImpulse anchor = route[j];
                if (anchor.Role != ImpulseRole.Correction) { continue; }
                if (!(anchor.Time > segStart + 0.5d) || anchor.Time > maxTime + 0.5d) { continue; }
                if (!world.TryBodyState(parent, anchor.Time, out Vector3d pa, out Vector3d va)) { return false; }
                if (!world.TryBodyState(parent, segStart, out Vector3d ps, out Vector3d vs)) { return false; }
                if (!UniversalKepler.TryPropagate(world.Mu(parent), anchor.WorldPos - pa, anchor.WorldVel - va,
                    segStart - anchor.Time, out Vector3d r, out Vector3d v))
                {
                    return false;
                }

                pos = ps + r;
                vel = vs + v;
                return pos.IsFinite && vel.IsFinite;
            }

            return false;
        }

        /// <summary>One leg: the planner's n-body propagator, or a two-body arc around the parent if it is unavailable.</summary>
        private static bool TryAdvance(IPlannerWorld world, IPlannerPropagator prop, int parent,
            double t0, Vector3d pos, Vector3d vel, double t1, out Vector3d outPos, out Vector3d outVel)
        {
            outPos = pos;
            outVel = vel;
            if (!(t1 > t0)) { return true; }

            if (prop != null)
            {
                try
                {
                    if (prop.TryPropagate(t0, pos, vel, t1, out outPos, out outVel)
                        && outPos.IsFinite && outVel.IsFinite)
                    {
                        return true;
                    }
                }
                catch (Exception)
                {
                    // fall through to the two-body arc
                }
            }

            if (!world.TryBodyState(parent, t0, out Vector3d p0, out Vector3d v0)
                || !world.TryBodyState(parent, t1, out Vector3d p1, out Vector3d v1))
            {
                return false;
            }

            if (!UniversalKepler.TryPropagate(world.Mu(parent), pos - p0, vel - v0, t1 - t0, out Vector3d r, out Vector3d v))
            {
                return false;
            }

            outPos = p1 + r;
            outVel = v1 + v;
            return outPos.IsFinite && outVel.IsFinite;
        }

        // ------------------------------------------------------------------ nodes

        private static void AddNode(NavRouteModel model, IPlannerWorld world, PlannedImpulse impulse,
            double burnS, int number, double flybyAltitude)
        {
            Vector3d rel = RelativeToParent(world, model.ParentBody, impulse.Time, impulse.WorldPos);
            double speedBefore = SpeedRelativeToBody(world, impulse.FrameBody, impulse.Time, impulse.WorldVel);
            double speedAfter = SpeedRelativeToBody(world, impulse.FrameBody, impulse.Time, impulse.WorldVel + impulse.DvWorld);

            var node = new NavRouteNode
            {
                Role = RoleOf(impulse.Role),
                Number = number,
                FrameBody = impulse.FrameBody,
                FrameName = BodyName(world, impulse.FrameBody),
                Label = impulse.Label,
                Time = impulse.Time,
                SinceDepartS = impulse.Time - model.DepartTime,
                RelPos = rel,
                DvWorld = impulse.DvWorld,
                DvMps = impulse.DvWorld.Magnitude,
                BurnS = burnS,
                SpeedBeforeMps = speedBefore,
                SpeedAfterMps = speedAfter,
                DistanceM = rel.Magnitude,
            };

            if (node.Role == NavRouteNodeRole.Flyby && double.IsFinite(flybyAltitude))
            {
                node.FlybyPeriapsisM = flybyAltitude;
            }

            model.Nodes.Add(node);
        }

        private static NavRouteNodeRole RoleOf(ImpulseRole role)
        {
            switch (role)
            {
                case ImpulseRole.Departure: return NavRouteNodeRole.Departure;
                case ImpulseRole.FlybyBurn: return NavRouteNodeRole.Flyby;
                case ImpulseRole.Capture: return NavRouteNodeRole.Capture;
                default: return NavRouteNodeRole.Correction;
            }
        }

        /// <summary>Burn durations in list order, with mass depletion from the departure mass.</summary>
        private static double[] BurnTimes(List<PlannedImpulse> impulses, double massKg, double thrustN, double ispS)
        {
            var burns = new double[impulses.Count];
            double ve = ispS * G0;
            double mass = massKg;
            if (!(thrustN > 0d) || !(ve > 0d) || !(mass > 0d)) { return burns; }

            for (int i = 0; i < impulses.Count; i++)
            {
                double dv = impulses[i].DvWorld.Magnitude;
                burns[i] = mass * (1d - Math.Exp(-dv / ve)) * ve / thrustN;
                mass *= Math.Exp(-dv / ve);
            }

            return burns;
        }

        // ------------------------------------------------------------------ states

        private static bool TryRelativeState(IPlannerWorld world, int body, int parent, double time,
            out Vector3d relPos, out Vector3d relVel)
        {
            relPos = relVel = Vector3d.Zero;
            if (!world.TryBodyState(body, time, out Vector3d p, out Vector3d v)) { return false; }
            if (!world.TryBodyState(parent, time, out Vector3d pp, out Vector3d pv)) { return false; }
            relPos = p - pp;
            relVel = v - pv;
            return relPos.IsFinite && relVel.IsFinite;
        }

        private static bool TryRelativeState(IPlannerWorld world, int parent, double time,
            Vector3d worldPos, Vector3d worldVel, out Vector3d relPos, out Vector3d relVel)
        {
            relPos = relVel = Vector3d.Zero;
            if (!world.TryBodyState(parent, time, out Vector3d pp, out Vector3d pv)) { return false; }
            relPos = worldPos - pp;
            relVel = worldVel - pv;
            return relPos.IsFinite && relVel.IsFinite;
        }

        private static Vector3d RelativeToParent(IPlannerWorld world, int parent, double time, Vector3d worldPos)
        {
            return world.TryBodyState(parent, time, out Vector3d pp, out _) ? worldPos - pp : Vector3d.Zero;
        }

        private static double SpeedRelativeToBody(IPlannerWorld world, int body, double time, Vector3d worldVel)
        {
            if (body < 0 || !world.TryBodyState(body, time, out _, out Vector3d bv)) { return worldVel.Magnitude; }
            return (worldVel - bv).Magnitude;
        }

        private static string BodyName(IPlannerWorld world, int index)
        {
            return index >= 0 && index < world.BodyCount ? (world.BodyName(index) ?? "?") : "?";
        }
    }
}
