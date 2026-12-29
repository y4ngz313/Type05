using System;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace AfterHours
{
    internal struct Frame : INetworkSerializeByMemcpy, IEquatable<Frame>
    {
#if ENSEMBLE
        internal const byte FlagAuthoritative = 1;
        internal const byte FlagParked = 2;
        internal const byte FlagStationCatch = 4;
#endif
        internal double Since;
        internal Vector3 Position;
        internal float Yaw;
#if RAFTER
        internal Perch Perch;
#endif
#if ENSEMBLE
        internal ClassicPose Held;
        internal ulong Target;
        internal double Stamp;
        internal float Phase;
        internal ushort Warp;
        internal bool Captured;
        internal byte MotionFlags;
#endif
        internal Act Action;

#if ENSEMBLE
        internal bool SamePayload(Frame other) => Since == other.Since && Position.Equals(other.Position)
            && Yaw == other.Yaw && Action == other.Action
            && Held.Equals(other.Held) && Target == other.Target && Captured == other.Captured
            && Phase == other.Phase && Warp == other.Warp && MotionFlags == other.MotionFlags;
#endif

        public bool Equals(Frame other) => Since == other.Since && Position.Equals(other.Position)
            && Yaw == other.Yaw && Action == other.Action
#if ENSEMBLE
            && Held.Equals(other.Held) && Target == other.Target && Captured == other.Captured
            && Stamp == other.Stamp && Phase == other.Phase && Warp == other.Warp
            && MotionFlags == other.MotionFlags
#endif
#if RAFTER
            && Perch.Height == other.Perch.Height && Perch.Since == other.Perch.Since &&
            Perch.Start == other.Perch.Start && Perch.Target == other.Perch.Target
#endif
            ;
    }

    internal sealed class Actor
    {
        internal readonly int Index;
        internal readonly NavMeshAgent Nav;
        internal readonly Rig Rig;
        internal readonly CapsuleCollider Hit;
        internal readonly Vector3 Home;
        internal readonly float RestYaw;
        internal readonly NetworkVariable<Frame> Wire;
        internal Act State;
        internal double Since, Until, NextHit;
        internal float Exposure;
#if RAFTER
        internal Perch Perch;
#endif
        internal bool Lit, Delayed;
        internal int Damage;
        internal PlayerControllerB Victim;
        internal ulong CaughtSlot, CaughtOwner;
#if ENSEMBLE
        internal bool StationCatch;
#endif
        internal Vector3 Aim = default;
        internal Vector3 Position => Nav.transform.position;
        private float eyeHeight = 1.6f;
        internal Vector3 Face => Position + Vector3.up * eyeHeight;
        internal Vector3 Forward => Nav.transform.forward;
        private double nextMessage;
        private bool initialized;
        private Vector3 displayed;
        private Quaternion heading;
#if ENSEMBLE
        private const float WarpDistanceSqr = 4f;
        private const double MinObserverLag = .075;
        private const double MaxObserverLag = .28;
        private const double DefaultInterval = .1;
        private const double FastInterval = .055;
        private const double JitterMargin = .025;
        private const int BufferCapacity = 12;

        private struct Snapshot
        {
            internal double Time;
            internal Frame Frame;
        }

        private bool travelReady;
        private Vector3 travelPos;
        private float travel;
        private ushort warp;
        private ushort lastRenderedWarp;
        private bool forcePublish;
        private float hostStopped;
        private bool hostParked;

        private Snapshot[] buffer;
        private int bufHead;
        private int bufCount;
        private bool hasWire;
        private Frame lastWire;
        private double lastRenderNow = double.NaN;
        private double renderTime = double.NaN;
        private double smoothedAge = .03;
        private double smoothedInterval = DefaultInterval;
        private double lastMoveStamp = double.NaN;
        private bool hasObserverLag;
        private float displayedPhase;
        private bool hasDisplayedPhase;
#endif

        internal Actor(int index, Rig rig, NetworkVariable<Frame> wire, CapsuleCollider hit, NavMeshAgent nav)
        {
            Index = index;
            Rig = rig;
#if ENSEMBLE
            eyeHeight *= ShowSet.Scale(index);
            hit.height *= ShowSet.Scale(index);
            hit.radius *= ShowSet.Scale(index);
#endif
            Wire = wire;
            Hit = hit;
            Nav = nav;
            if (nav)
            {
                Routes.Configure(nav);
#if ENSEMBLE
                nav.acceleration = ClassicPlayback.Acceleration;
                nav.angularSpeed = index == 3 ? 460 : 320;
#endif
                Home = nav.transform.position;
                RestYaw = nav.transform.eulerAngles.y;
#if ENSEMBLE
                travelPos = Home;
                travelReady = true;
#endif
            }
        }

        internal void Set(Act state, double now, double duration = double.PositiveInfinity, bool stop = true)
        {
#if ENSEMBLE
            AdvanceTravel(State, 0f);
            if (state == Act.Play || state == Act.Hidden || state == Act.Dead ||
                (State == Act.None && state == Act.Closed) ||
                (State == Act.Idle && state == Act.Cue) ||
                (State == Act.Closed && state == Act.Peek))
            {
                travel = 0f;
            }
            if (state != Act.Warning)
            {
                hostStopped = 0f;
                hostParked = false;
            }
#endif
            if (stop && Nav.isActiveAndEnabled && Nav.isOnNavMesh)
            {
                Nav.isStopped = true;
                Nav.ResetPath();
                Nav.velocity = Vector3.zero;
            }
#if ENSEMBLE
            if (Plugin.TraceEncounter.Value)
                Plugin.Log.LogInfo($"[Stage {now:F2}] performer={Index} {State} -> {state} at {Position}");
#endif
#if RAFTER
            if (Rules.Stunned(state) || state == Act.Dead) Perch.Set(0, now);
#endif
            State = state;
            Since = now;
            Until = now + duration;
            Delayed = false;
            Victim = null;
#if ENSEMBLE
            StationCatch = false;
#endif
        }

        internal bool Go(Vector3 destination, float speed, float stoppingDistance = .15f)
        {
            if (!Nav.isActiveAndEnabled || !Nav.isOnNavMesh) return false;
            Nav.stoppingDistance = stoppingDistance;
            Nav.speed = speed;
            Nav.isStopped = false;
            return Nav.SetDestination(destination);
        }

        internal void Turn(Vector3 point)
        {
            Vector3 direction = Vector3.ProjectOnPlane(point - Position, Vector3.up);
            if (direction.sqrMagnitude > .0001f) Nav.transform.rotation = Quaternion.LookRotation(direction);
        }

        internal bool Flash(float dt)
        {
            if (!Routes.Beam(Face))
            {
                Lit = false;
                Exposure = 0;
                return false;
            }
            Exposure += dt;
            if (Lit || Exposure < Rules.Exposure) return false;
            return Lit = true;
        }

        internal void Publish(double now)
        {
            var last = Wire.Value;
#if ENSEMBLE
            AdvanceTravel(State, Time.deltaTime);
#endif
            bool unchanged = last.Action == State && last.Since == Since;
#if ENSEMBLE
            if (last.Captured && !Victim) unchanged = false;
            if (forcePublish) unchanged = false;
#endif
            if (unchanged && now < nextMessage) return;
            nextMessage = now + (Rules.Running(State) ? .055 : .1);
            var frame = new Frame { Position = Position, Yaw = Nav.transform.eulerAngles.y,
                Action = State, Since = Since };
#if RAFTER
            frame.Perch = Perch;
#endif
#if ENSEMBLE
            frame.Phase = travel;
            frame.Warp = warp;
            frame.MotionFlags = (byte)(Frame.FlagAuthoritative | (hostParked ? Frame.FlagParked : 0));
            // Capture the last displayed sample once on the host, even mid-transition.
            // A later observer receives this bookmark with the same authoritative hold.
            if (State == Act.Held)
                frame.Held = last.Action == Act.Held && last.Since == Since ? last.Held : Rig.Displayed;
            if (State == Act.Strike && (ClassicPlayback.Paired(Index) || Index == 3) && Victim)
            {
                frame.Captured = true;
                frame.Target = CaughtSlot;
                if (Index == 3 && StationCatch)
                    frame.MotionFlags |= Frame.FlagStationCatch;
            }
            if (!frame.SamePayload(last))
            {
                frame.Stamp = now;
                Wire.Value = frame;
            }
            forcePublish = false;
#else
            if (!frame.Equals(last)) Wire.Value = frame;
#endif
        }

        internal void Render(double now, bool server)
        {
            Frame f = Wire.Value;
            if (f.Action == Act.None) return;
            Transform root = Rig.Root;
#if ENSEMBLE
            Hit.center = Vector3.up * ShowSet.Scale(Index);
            if (server)
            {
                AdvanceTravel(State, 0f);
                displayed = Position;
                heading = Nav.transform.rotation;
                root.SetPositionAndRotation(displayed, heading);
                bool warpSnap = !initialized || warp != lastRenderedWarp;
                lastRenderedWarp = warp;
                initialized = true;
                Hit.enabled = f.Action != Act.Hidden && f.Action != Act.Dead;
                Rig.Pose(f.Action, f.Since, now, f.Held, travel, warpSnap, hostParked);
                return;
            }
            RenderObserver(f, now, root);
            return;
#else
            Vector3 to = server ? Position : f.Position;
            // Smooth in world space so a moving lead cannot drag the other three on observers.
            float blend = server || !initialized || (displayed - to).sqrMagnitude > 6 ? 1 : 1 - Mathf.Exp(-25 * Time.deltaTime);
            displayed = Vector3.Lerp(displayed, to, blend);
            Quaternion facing = server ? Nav.transform.rotation : Quaternion.Euler(0, f.Yaw, 0);
            heading = blend == 1 ? facing : Quaternion.Slerp(heading, facing, blend);
            root.SetPositionAndRotation(displayed, heading);
            initialized = true;
#if RAFTER
            float amount = f.Perch.Amount(now);
            eyeHeight = Mathf.Lerp(1.3f, f.Perch.Height - 1.3f, amount);
            Hit.center = Vector3.up * Mathf.Lerp(.85f, f.Perch.Height - .8f, amount);
            Rig.Pose(f.Action, f.Since, now, f.Perch.Height, amount);
#else
            Hit.center = Vector3.up;
            Rig.Pose(f.Action, f.Since, now);
#endif
            Hit.enabled = f.Action != Act.Hidden && f.Action != Act.Dead;
#endif
        }
#if ENSEMBLE
        private void AdvanceTravel(Act state, float dt)
        {
            if (!Nav) return;
            Vector3 current = Position;
            if (!travelReady)
            {
                travelPos = current;
                travelReady = true;
                return;
            }
            Vector3 delta = current - travelPos;
            travelPos = current;
            if (delta.sqrMagnitude >= WarpDistanceSqr)
            {
                warp++;
                forcePublish = true;
                hostStopped = 0f;
                hostParked = false;
                return;
            }
            float moved = 0f;
            if (ClassicPlayback.Moving(state))
            {
                delta.y = 0;
                moved = delta.magnitude;
                if (moved > 0f && moved < 2f) travel += moved;
            }
            if (dt > 0f)
            {
                if (state == Act.Warning)
                {
                    hostStopped = moved < .001f ? hostStopped + dt : 0f;
                    bool nextParked = hostStopped >= .18f;
                    if (nextParked != hostParked)
                    {
                        hostParked = nextParked;
                        forcePublish = true;
                    }
                }
                else
                {
                    hostStopped = 0f;
                    hostParked = false;
                }
            }
        }

        private Snapshot At(int offset) => buffer[(bufHead + offset) % BufferCapacity];
        private Snapshot Latest() => buffer[(bufHead + bufCount - 1) % BufferCapacity];

        private void ClearBuffer(double time, Frame frame)
        {
            buffer ??= new Snapshot[BufferCapacity];
            bufHead = 0;
            bufCount = 1;
            buffer[0] = new Snapshot { Time = time, Frame = frame };
        }

        private void PushSnapshot(double time, Frame frame)
        {
            buffer ??= new Snapshot[BufferCapacity];
            if (bufCount == BufferCapacity)
            {
                bufHead = (bufHead + 1) % BufferCapacity;
                bufCount--;
            }
            buffer[(bufHead + bufCount) % BufferCapacity] = new Snapshot { Time = time, Frame = frame };
            bufCount++;
        }

        private void PruneOld(double keepTime)
        {
            while (bufCount > 2 && At(1).Time <= keepTime)
            {
                bufHead = (bufHead + 1) % BufferCapacity;
                bufCount--;
            }
        }

        private void RenderObserver(Frame f, double now, Transform root)
        {
            // Graceful fallback if an external producer left authoritative motion fields unset.
            if ((f.MotionFlags & Frame.FlagAuthoritative) == 0)
            {
                Vector3 to = f.Position;
                bool snap = !initialized || (displayed - to).sqrMagnitude >= WarpDistanceSqr ||
                    f.Action == Act.Held || f.Action == Act.Strike || f.Captured;
                float blend = snap ? 1f : 1f - Mathf.Exp(-25f * Time.deltaTime);
                displayed = Vector3.Lerp(displayed, to, blend);
                Quaternion facing = Quaternion.Euler(0, f.Yaw, 0);
                heading = snap ? facing : Quaternion.Slerp(heading, facing, blend);
                root.SetPositionAndRotation(displayed, heading);
                initialized = true;
                Hit.enabled = f.Action != Act.Hidden && f.Action != Act.Dead;
                Rig.Pose(f.Action, f.Since, now, f.Held, float.NaN, snap, null);
                return;
            }

            bool immediateSnap = !initialized || f.Action == Act.Windup || f.Action == Act.Strike || f.Captured ||
                f.Action == Act.Hidden || f.Action == Act.Dead;
            bool wireChanged = !hasWire || !f.Equals(lastWire);
            bool discontinuous = !initialized;

            if (wireChanged)
            {
                Frame raw = f;
                double stamp = !double.IsNaN(f.Stamp) && !double.IsInfinity(f.Stamp) ? f.Stamp : now;
                f.Phase = !float.IsNaN(f.Phase) && !float.IsInfinity(f.Phase) && f.Phase >= 0f ? f.Phase : 0f;

                bool warpJump = hasWire && (f.Warp != lastWire.Warp ||
                    (f.Position - lastWire.Position).sqrMagnitude >= WarpDistanceSqr);
                double nominal = Rules.Running(f.Action) ? FastInterval : DefaultInterval;
                bool movingPacket = ClassicPlayback.Moving(f.Action) || (hasWire && ClassicPlayback.Moving(lastWire.Action));
                double rawAge = now - stamp;

                if (!hasObserverLag)
                {
                    smoothedAge = rawAge >= 0 && rawAge < .25 ? rawAge : .03;
                    smoothedInterval = nominal;
                    hasObserverLag = true;
                }
                else
                {
                    if (hasWire && Rules.Running(f.Action) != Rules.Running(lastWire.Action))
                        smoothedInterval = nominal;
                    if (movingPacket && !warpJump)
                    {
                        double age = Math.Clamp(rawAge, 0, .2);
                        smoothedAge = age > smoothedAge
                            ? smoothedAge + (age - smoothedAge) * .35
                            : smoothedAge + (age - smoothedAge) * .08;
                        if (!double.IsNaN(lastMoveStamp))
                        {
                            double gap = stamp - lastMoveStamp;
                            if (gap >= .02 && gap <= .18)
                            {
                                double clamped = Math.Clamp(gap, nominal * .8, .15);
                                smoothedInterval = smoothedInterval + (clamped - smoothedInterval) * .2;
                            }
                        }
                    }
                }
                lastMoveStamp = ClassicPlayback.Moving(f.Action) ? stamp : double.NaN;

                double ingestLag = Math.Clamp(smoothedAge + smoothedInterval + JitterMargin, MinObserverLag, MaxObserverLag);
                if (immediateSnap || warpJump || bufCount == 0)
                {
                    ClearBuffer(stamp, f);
                    discontinuous = true;
                    renderTime = ClassicPlayback.Moving(f.Action) ? stamp : now - ingestLag;
                    lastRenderNow = now;
                }
                else
                {
                    var prev = Latest();
                    if (stamp <= prev.Time)
                    {
                        buffer[(bufHead + bufCount - 1) % BufferCapacity] = new Snapshot { Time = prev.Time, Frame = f };
                    }
                    else
                    {
                        bool spatialChanged = (f.Position - prev.Frame.Position).sqrMagnitude > 1e-6f ||
                            Mathf.Abs(Mathf.DeltaAngle(f.Yaw, prev.Frame.Yaw)) > .05f ||
                            Mathf.Abs(f.Phase - prev.Frame.Phase) > 1e-4f;
                        if (spatialChanged && stamp - prev.Time > nominal * 1.8)
                        {
                            double desired = now - ingestLag;
                            double clockBase = double.IsNaN(renderTime) ? desired : Math.Max(renderTime, desired);
                            double anchorTime = Math.Max(prev.Time, Math.Min(clockBase, stamp - nominal));
                            if (anchorTime > prev.Time + 1e-4 && anchorTime < stamp - 1e-4)
                            {
                                var anchor = prev.Frame;
                                if (!ClassicPlayback.Moving(anchor.Action) && ClassicPlayback.Moving(f.Action))
                                {
                                    anchor.Action = f.Action;
                                    anchor.Since = f.Since;
                                }
                                PushSnapshot(anchorTime, anchor);
                                if (renderTime < anchorTime) renderTime = anchorTime;
                            }
                        }
                        PushSnapshot(stamp, f);
                    }
                }
                lastWire = raw;
                hasWire = true;
            }

            double targetLag = Math.Clamp(smoothedAge + smoothedInterval + JitterMargin, MinObserverLag, MaxObserverLag);
            double targetTime = now - targetLag;
            double newestTime = Latest().Time;
            bool latestMoving = ClassicPlayback.Moving(Latest().Frame.Action);

            if (!wireChanged || !discontinuous)
            {
                double dtNow = double.IsNaN(lastRenderNow) ? 0 : Math.Clamp(now - lastRenderNow, 0, .25);
                if (double.IsNaN(renderTime))
                {
                    renderTime = latestMoving ? Math.Min(targetTime, newestTime) : targetTime;
                }
                else
                {
                    double error = targetTime - renderTime;
                    if (Math.Abs(error) > .4)
                        renderTime = targetTime;
                    else
                    {
                        double rate = Math.Clamp(1.0 + error * 2.5, .85, 1.15);
                        renderTime += dtNow * rate;
                    }
                }
                if (latestMoving && renderTime > newestTime)
                    renderTime = newestTime;
            }
            lastRenderNow = now;

            PruneOld(renderTime);

            Frame display;
            Vector3 pos;
            float yaw;
            float phase;

            if (bufCount <= 1 || renderTime <= At(0).Time)
            {
                var s = At(0);
                display = s.Frame;
                pos = display.Position;
                yaw = display.Yaw;
                phase = display.Phase;
            }
            else if (renderTime >= newestTime)
            {
                var s = Latest();
                display = s.Frame;
                pos = display.Position;
                yaw = display.Yaw;
                phase = display.Phase;
            }
            else
            {
                Snapshot a = At(0);
                Snapshot b = At(1);
                for (int i = 1; i < bufCount; i++)
                {
                    var cand = At(i);
                    if (cand.Time >= renderTime)
                    {
                        a = At(i - 1);
                        b = cand;
                        break;
                    }
                }
                double span = b.Time - a.Time;
                float u = span > 1e-5 ? Mathf.Clamp01((float)((renderTime - a.Time) / span)) : 1f;

                bool aMoving = ClassicPlayback.Moving(a.Frame.Action);
                bool bMoving = ClassicPlayback.Moving(b.Frame.Action);
                bool movedSeg = (b.Frame.Position - a.Frame.Position).sqrMagnitude > 1e-6f;

                if (u >= 1f)
                    display = b.Frame;
                else if (!aMoving && bMoving && (movedSeg || renderTime >= b.Frame.Since))
                    display = b.Frame;
                else
                    display = a.Frame;

                pos = Vector3.Lerp(a.Frame.Position, b.Frame.Position, u);
                yaw = Mathf.LerpAngle(a.Frame.Yaw, b.Frame.Yaw, u);
                if (ClassicPlayback.Moving(display.Action) && b.Frame.Phase >= a.Frame.Phase)
                    phase = Mathf.Lerp(a.Frame.Phase, b.Frame.Phase, u);
                else
                    phase = display.Phase;
            }

            if (initialized && (pos - displayed).sqrMagnitude >= WarpDistanceSqr)
                discontinuous = true;
            if (hasDisplayedPhase && ClassicPlayback.Moving(display.Action) && phase < displayedPhase - 1e-3f)
                discontinuous = true;

            displayed = pos;
            heading = Quaternion.Euler(0, yaw, 0);
            displayedPhase = phase;
            hasDisplayedPhase = true;
            initialized = true;
            root.SetPositionAndRotation(displayed, heading);

            bool liveClock = display.Action == Act.Play || display.Action == Act.Rehearse ||
                display.Action == Act.Closed || display.Action == Act.Peek || display.Action == Act.Ready ||
                display.Action == Act.Windup || display.Action == Act.Strike || display.Action == Act.Held ||
                display.Action == Act.Hidden || display.Action == Act.Dead;
            bool parked = (display.MotionFlags & Frame.FlagParked) != 0;
            double evalNow = liveClock || parked ? now : renderTime;

            Hit.enabled = display.Action != Act.Hidden && display.Action != Act.Dead;
            Rig.Pose(display.Action, display.Since, evalNow, display.Held, phase, discontinuous, parked);
        }
#endif
    }
}
