using System;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        private const string BloodFootLeftName = "bone_leg_foot_l";
        private const string BloodFootRightName = "bone_leg_foot_r";
        private const string BloodHandName = "blood_hand_left";
        private const string BloodHandRingName = "blood_hand_ring_left";

        // Water this far under the floor a print would land on still keeps the print off.
        private const float BloodWaterBelowFloor = 0.1f;

        // The radius of the overlap at the floor point that finds water a ray starting inside it never reports.
        private const float BloodWaterProbeRadius = 0.05f;

        private static readonly RaycastHit[] BloodHits = new RaycastHit[16];
        private static readonly Collider[] BloodWaterOverlaps = new Collider[16];

        // Host only: the last catch serial a kill was credited for; serials start at 1, so 0 is none.
        private int _bloodCreditedSerial;

        // Every machine, from spawn to release: the coat on the robot's renderers, the foot bones the prints land under
        // (left, right) and the two left-hand attachments the drops fall from. The print pool and the drip are made at
        // their first use.
        private Type05BloodCoat _bloodCoat;
        private Type05FootprintPool _bloodPrints;
        private Type05BloodDrip _bloodDrip;
        private readonly Transform[] _bloodFeet = new Transform[2];
        private Transform _bloodHand;
        private Transform _bloodHandRing;
        private bool _bloodCanDrip;

        // Every machine: the prints the last credited kill still allows, the side and frame of the last step and print,
        // and each foot's last print (left, right) on the local clock.
        private int _bloodBudget;
        private bool _bloodStepLeft;
        private int _bloodFrame = -1;
        private readonly bool[] _bloodHasPrint = new bool[2];
        private readonly Vector3[] _bloodPrintAt = new Vector3[2];
        private readonly float[] _bloodPrintTime = new float[2];

        // Every machine: the robot's position last frame, which gives the drops its velocity.
        private Vector3 _bloodLastPosition;
        private bool _bloodHasPosition;

        /// <summary>
        /// Host: called when it has confirmed that an execution killed its victim. The live catch's serial credits the
        /// body the mind stands in one coat level, up to the cap, and restarts its drip and print budget; a serial
        /// already credited changes nothing and is logged.
        /// </summary>
        internal void CreditBloodKill()
        {
            if (!IsServer)
                return;

            Type05State state = State;
            if (!Type05BloodRules.TryCredit(state.BloodLevel, _catchSerial, _bloodCreditedSerial, out byte level))
            {
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] blood-skip robot={NetworkObjectId} serial={_catchSerial} last={_bloodCreditedSerial} reason=stale"));
                return;
            }

            double now = ServerNow;
            _bloodCreditedSerial = _catchSerial;
            WriteState(Type05BloodRules.WithCredit(state, level, now));
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] blood-credit robot={NetworkObjectId} body={state.BodyIndex} serial={_catchSerial} old={state.BloodLevel} level={level} at={now:F3}"));
        }

        // Every machine: the coat on every renderer under the robot, and the foot bones and hand attachments; a missing
        // foot leaves no prints and a missing attachment no drip. The spawn apply then shows the state's coat.
        // Host, after the spawn decision: a mind that woke or is held in a body takes that body's coat from the ledger,
        // which read it from the body's prop, so a body bloodied by an earlier mind this round stays bloody. The write is
        // inside the spawn, so the spawn message carries it.
        private void OnNetworkSpawnBlood()
        {
            _bloodCoat = new Type05BloodCoat(GetComponentsInChildren<Renderer>(true));
            _bloodFeet[0] = PrefabPrep.FindChildRecursive(transform, BloodFootLeftName);
            _bloodFeet[1] = PrefabPrep.FindChildRecursive(transform, BloodFootRightName);
            _bloodHand = PrefabPrep.FindChildRecursive(transform, BloodHandName);
            _bloodHandRing = PrefabPrep.FindChildRecursive(transform, BloodHandRingName);
            _bloodCanDrip = _bloodHand != null && _bloodHandRing != null;
            string missing = (_bloodFeet[0] == null ? " " + BloodFootLeftName : string.Empty)
                + (_bloodFeet[1] == null ? " " + BloodFootRightName : string.Empty)
                + (_bloodHand == null ? " " + BloodHandName : string.Empty)
                + (_bloodHandRing == null ? " " + BloodHandRingName : string.Empty);
            if (missing.Length > 0)
                Plugin.Log.LogWarning(
                    $"[Type05] blood robot={NetworkObjectId}: missing{missing}; a missing foot leaves no prints, a missing hand attachment no drip");

            if (!IsServer || _declined || _ledger == null)
                return;

            int body = State.BodyIndex;
            if ((uint)body >= (uint)_ledger.Count)
                return;

            byte level = _ledger.Record(body).Shown.BloodLevel;
            if (level != State.BloodLevel)
                WriteState(Type05BloodRules.WithBody(State, level));
        }

        // Every machine, at the spawn apply and at each new state. A new credited kill gives this machine a fresh print
        // budget and fades a risen coat in; otherwise the coat snaps to the state's level, and always on a new body, which
        // ends a fade the last body started. A spawn, a new body or a cleared kill time ends the budget, so a late joiner
        // and a hand-over replay no prints.
        private void ApplyBlood(in Type05State previous, in Type05State current, bool spawn)
        {
            if (_bloodCoat == null)
                return;

            if (Type05BloodRules.IsNewCredit(previous, current, spawn))
            {
                _bloodBudget = Type05BloodTuning.PrintsPerKill;
                if (Type05BloodRules.CoatRose(previous, current, spawn))
                    _bloodCoat.FadeTo(current.BloodLevel, ServerNow);
                else
                    _bloodCoat.Show(current.BloodLevel);
            }
            else if (spawn || previous.BodyIndex != current.BodyIndex || current.BloodLevel != _bloodCoat.Shown)
            {
                _bloodCoat.Show(current.BloodLevel);
            }

            if (spawn || previous.BodyIndex != current.BodyIndex || (previous.BloodKillAt > 0.0 && current.BloodKillAt <= 0.0))
            {
                _bloodBudget = 0;
                _bloodHasPrint[0] = false;
                _bloodHasPrint[1] = false;
            }

            if (!spawn && previous.BloodLevel == current.BloodLevel && previous.BloodKillAt.Equals(current.BloodKillAt))
                return;

            string killAge = current.BloodKillAt > 0.0 ? FormattableString.Invariant($"{ServerNow - current.BloodKillAt:F2}") : "-";
            Plugin.Log.LogInfo(
                $"[Type05] blood-sync robot={NetworkObjectId} body={current.BodyIndex} level={current.BloodLevel} killAge={killAge} spawn={(spawn ? 1 : 0)}");
        }

        // Every machine, every frame, allocating nothing: the coat's fade, the drip from the left hand while it runs and the
        // prints' fade.
        private void UpdateBlood()
        {
            if (_bloodCoat == null)
                return;

            double now = ServerNow;
            if (_bloodCoat.Fading)
                _bloodCoat.Tick(now);

            Vector3 position = transform.position;
            float delta = Time.deltaTime;
            Vector3 velocity = _bloodHasPosition && delta > 0f ? (position - _bloodLastPosition) / delta : Vector3.zero;
            _bloodLastPosition = position;
            _bloodHasPosition = true;
            if (_bloodCanDrip && Type05BloodAssets.DripReady)
            {
                Type05State state = State;
                bool awake = Type05BloodRules.IsAwakePhase(state.Phase);
                if (_bloodDrip == null && Type05BloodRules.DripLive(state.BloodKillAt, now, awake))
                    _bloodDrip = new Type05BloodDrip(NetworkObjectId);
                if (_bloodDrip != null)
                    _bloodDrip.Tick(now, state.BloodKillAt, awake, velocity, _bloodHand, _bloodHandRing);
            }

            if (_bloodPrints != null)
                _bloodPrints.Tick(Time.time);
        }

        // Every machine, from an accepted footstep cue: a print under that foot while the credited kill's budget lasts, on a
        // flat floor with no water over or around it and away from the same foot's live print. A step with no side takes
        // the other foot from the last step, the left first. A ray whose hit buffer fills finds no floor, since a full
        // buffer need not hold the nearest hits.
        private void OnBloodStep(byte side)
        {
            if (_bloodBudget <= 0 || !Type05BloodAssets.PrintsReady)
                return;

            bool left = side == (byte)Type05FootSide.Left || (side != (byte)Type05FootSide.Right && !_bloodStepLeft);
            _bloodStepLeft = left;
            int foot = left ? 0 : 1;
            Transform bone = _bloodFeet[foot];
            if (bone == null)
                return;

            Vector3 root = transform.position;
            Vector3 anchor = bone.position + transform.forward * Type05BloodTuning.FootForward
                + transform.right * (left ? -Type05BloodTuning.FootLateral : Type05BloodTuning.FootLateral);
            Vector3 origin = new Vector3(anchor.x,
                Mathf.Max(anchor.y + Type05BloodTuning.ProbeAboveFoot, root.y + Type05BloodTuning.ProbeAboveRoot), anchor.z);
            int hits = Physics.RaycastNonAlloc(origin, Vector3.down, BloodHits, origin.y - (root.y - Type05BloodTuning.ProbeBelowRoot),
                Physics.AllLayers, QueryTriggerInteraction.Collide);
            int mask = StartOfRound.Instance != null ? StartOfRound.Instance.collidersAndRoomMaskAndDefault : Physics.DefaultRaycastLayers;
            int floor = -1;
            for (int i = 0; i < hits && hits < BloodHits.Length; i++)
            {
                Collider hitCollider = BloodHits[i].collider;
                if (!hitCollider.isTrigger && (mask & (1 << hitCollider.gameObject.layer)) != 0
                    && (floor < 0 || BloodHits[i].distance < BloodHits[floor].distance))
                    floor = i;
            }

            bool water = false;
            float reach = floor >= 0 ? BloodHits[floor].distance + BloodWaterBelowFloor : 0f;
            for (int i = 0; i < hits && floor >= 0 && !water; i++)
                water = BloodHits[i].distance <= reach && IsWater(BloodHits[i].collider);
            if (floor >= 0 && !water)
                water = WaterAround(BloodHits[floor].point);

            char sideName = left ? 'L' : 'R';
            Vector3 normal = floor >= 0 ? BloodHits[floor].normal : Vector3.up;
            if (!Type05BloodRules.FloorAccepts(floor >= 0, normal.y, water))
            {
                string reason = floor < 0 ? "miss" : normal.y < Type05BloodTuning.FloorMinNormalY ? "steep" : "water";
                Plugin.Log.LogInfo($"[Type05] blood-print robot={NetworkObjectId} side={sideName} remaining={_bloodBudget} reason={reason}");
                return;
            }

            Vector3 point = BloodHits[floor].point;
            float now = Time.time;
            if (Type05BloodRules.TooClose(_bloodHasPrint[foot], ToPoint(_bloodPrintAt[foot]), now - _bloodPrintTime[foot], ToPoint(point)))
            {
                Plugin.Log.LogInfo($"[Type05] blood-print robot={NetworkObjectId} side={sideName} remaining={_bloodBudget} reason=spacing");
                return;
            }

            int frame = Type05BloodRules.NextFrame(_bloodFrame, UnityEngine.Random.Range(0, Type05BloodTuning.PrintFrames - 1));
            float pressure = UnityEngine.Random.Range(Type05BloodTuning.PressureMin, Type05BloodTuning.PressureMax);
            if (_bloodPrints == null)
                _bloodPrints = new Type05FootprintPool();
            _bloodPrints.Place(point, normal, transform.forward, frame, _bloodBudget, pressure, now);
            _bloodBudget--;
            _bloodFrame = frame;
            _bloodHasPrint[foot] = true;
            _bloodPrintAt[foot] = point;
            _bloodPrintTime[foot] = now;
            Plugin.Log.LogInfo($"[Type05] blood-print robot={NetworkObjectId} side={sideName} remaining={_bloodBudget} frame={frame}");
        }

        // Water at a floor point, which a ray starting inside the water never reports; a full overlap buffer cannot rule
        // water out, so it counts as water.
        private static bool WaterAround(Vector3 point)
        {
            int count = Physics.OverlapSphereNonAlloc(point, BloodWaterProbeRadius, BloodWaterOverlaps, Physics.AllLayers,
                QueryTriggerInteraction.Collide);
            bool water = count == BloodWaterOverlaps.Length;
            for (int i = 0; i < count && !water; i++)
                water = IsWater(BloodWaterOverlaps[i]);
            return water;
        }

        private static bool IsWater(Collider collider) =>
            collider.isTrigger && collider.TryGetComponent(out QuicksandTrigger quicksand) && quicksand.isWater;

        // Every machine, at despawn and at destroy: the coat's and the loose plates' composites, the fade textures, the print
        // pool and the drip. Only the first call logs.
        private void ReleaseBlood(string reason)
        {
            for (int slot = 0; slot < _loosePlateCoats.Length; slot++)
                ReleaseLoosePlateCoat(slot);
            if (_bloodCoat == null && _bloodPrints == null && _bloodDrip == null)
                return;

            int prints = _bloodPrints != null ? _bloodPrints.Active : 0;
            int drops = _bloodDrip != null ? _bloodDrip.ActiveDrops : 0;
            _bloodCoat?.Release();
            _bloodPrints?.Release();
            _bloodDrip?.Release();
            _bloodCoat = null;
            _bloodPrints = null;
            _bloodDrip = null;
            _bloodBudget = 0;
            Plugin.Log.LogInfo(
                $"[Type05] blood-release robot={NetworkObjectId} reason={reason} prints={prints} drops={drops} composites={Type05BloodAssets.CompositeCount}");
        }
    }
}
