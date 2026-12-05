using System;
using GameNetcodeStuff;
using UnityEngine;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // Host only, from spawn to despawn: who hurt the robot, its recognition and what it learned of players' escapes
        // (the personality), and the search memory. A reboot ends the running recognition only.
        private Type05Personality _personality;
        private Type05SearchMemory _memory;
        // The seen pick's factor per slot, the senses' DistanceFactors; made with the senses.
        private float[] _selectionFactors;
        // The temper the last personality temper line showed.
        private float _loggedTemper;

        // Host, at spawn after the spawn decision; a declined spawn has none.
        private void OnNetworkSpawnPersonality()
        {
            if (!IsServer || _declined)
                return;

            _personality = new Type05Personality();
            _memory = new Type05SearchMemory();
        }

        // Despawn, round reset and unload: everything learned goes, with the search's plan and world.
        private void OnNetworkDespawnPersonality()
        {
            _plan?.Clear();
            ResetSearchAction();
            _searchHasGoal = false;
            _plan = null;
            _world = null;
            _personality?.Clear();
            _memory?.Clear();
            _personality = null;
            _memory = null;
            _selectionFactors = null;
        }

        // A part of the personality runs with Personality, SearchTactics and its own key on: the addon's personality
        // runs only with its intelligence on.
        private static bool PersonalityPart(bool part) =>
            part && Plugin.ModConfig.Personality.Value && Plugin.ModConfig.SearchTactics.Value;

        // The temper from the reactor's health over its latched maximum; 0 with PersonalityDamage's part off.
        private float Temper() =>
            PersonalityPart(Plugin.ModConfig.PersonalityDamage.Value) ? Type05Personality.Temper(State.ReactorHealth, _reactorMax) : 0f;

        // Host, every frame before the sense tick's gate: the temper sets the next tick's cadence and the sighting
        // threshold. A change of temper is logged.
        private void ApplyTemper(double ruleNow)
        {
            float temper = Temper();
            _senses.CadenceSeconds = Type05Personality.CadenceSeconds(temper);
            _senses.SightThreshold = Type05Personality.SightThreshold(Type05SearchTuning.BaseSightThreshold, temper);
            if (temper == _loggedTemper)
                return;

            _loggedTemper = temper;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] personality temper robot {NetworkObjectId} at {ruleNow:F3} reactor {State.ReactorHealth:F2}/{_reactorMax:F2} temper {temper:F2} cadence {_senses.CadenceSeconds:F3} threshold {_senses.SightThreshold:F2}"));
        }

        // Host, every sense tick before its pick: each slot's holder's factor on their squared distance, 0.85 for a recent
        // attacker; 1 for everyone with PersonalityRecognition's part off.
        private void FillSelectionFactors(double ruleNow)
        {
            bool on = PersonalityPart(Plugin.ModConfig.PersonalityRecognition.Value);
            for (int slot = 0; slot < _selectionFactors.Length; slot++)
                _selectionFactors[slot] = on ? _personality.SelectionFactor(slot, _senses.ClientId(slot), ruleNow) : 1f;
        }

        // A hunt begun from a sense tick: the player the tick's sample shows visible is an actual sighting.
        private void HuntSighting(int slot, double ruleNow)
        {
            if (Type05Sight.Visible(_senses.Sample(slot), _sensesSettings))
                ActualSighting(slot, _senses.ClientId(slot), _senses.Feet(slot), ruleNow);
        }

        // An actual sighting of the holder of slot at feet, a real stimulus: the search memory takes it, the sight
        // history takes the feet, and a recent attacker is recognised for the chase, with the looking cue when the
        // personality cues. The line marks a recognition's start and every cue.
        private void ActualSighting(int slot, ulong clientId, Type05Point feet, double ruleNow)
        {
            DirectorStimulus(ruleNow);
            Type05Config config = Plugin.ModConfig;
            if (config.SearchTactics.Value)
                SightMemory(slot, clientId, feet, ruleNow);
            if (PersonalityPart(config.PersonalityLearning.Value))
                _personality.Watch(slot, clientId, feet, ruleNow);
            if (!PersonalityPart(config.PersonalityRecognition.Value))
                return;

            bool recognised = _personality.Recognized(slot, clientId, ruleNow);
            if (!_personality.Sighted(slot, clientId, ruleNow, out bool cue) || (recognised && !cue))
                return;

            if (cue)
                PlayCueHost(LookingCue, PersonalityLookVolume, group: Type05CueGroup.Personality);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] personality recognition robot {NetworkObjectId} at {ruleNow:F3} slot {slot} client {clientId} until {_personality.RecognizedUntil:F3} factor {Type05Personality.ChaseFactor(Temper(), true):F2} cue {Flag(cue)}"));
        }

        // An actual sighting with SearchTactics on, as the search memory takes it: evidence of strength 1 with
        // InvestigationMemory on, and the observed sighting with the player's crouch, which with HidingMemory on also
        // learns the hiding area and the holder's hiding kind. The memory measures velocity only between two actual
        // sightings, so no position the robot did not see reaches it. A sighting the memory records is the seal's
        // observation, logged.
        private void SightMemory(int slot, ulong clientId, Type05Point feet, double ruleNow)
        {
            Type05Config config = Plugin.ModConfig;
            if (config.InvestigationMemory.Value)
                _memory.Observe(_world, feet, Type05Certainty.Sight, 0f, false, ruleNow);
            _memory.Sighted(_world, slot, clientId, feet, StartOfRound.Instance.allPlayerScripts[slot].isCrouching,
                config.HidingMemory.Value, ruleNow);
            if (_memory.HasObservation && _memory.ObservationTime == ruleNow)
                LogObservation(slot, clientId, ruleNow);
        }

        // Host, from ReceiveHit for each hit it takes with force above zero, before a depletion or a flinch. A valid
        // attacker's hit is recorded. A hit that empties the reactor tells nothing more; the depletion clears the hearing.
        // An attacker the last sense tick saw is a sighting the sight gauge carries. Otherwise, while the robot hears,
        // the hit is one sound clue beside the robot on the side the hitter aims from, stamped with the attacker.
        private void HitNotice(PlayerControllerB hitter, int hitID, bool depletes)
        {
            StartOfRound round = StartOfRound.Instance;
            if (round == null)
                return;

            double ruleNow = RuleNow;
            bool valid = hitter != null && hitter.isPlayerControlled && !hitter.isPlayerDead
                && hitter.playerClientId < (ulong)round.allPlayerScripts.Length;
            int slot = valid ? (int)hitter.playerClientId : Type05State.NoTarget;
            ulong clientId = valid ? hitter.actualClientId : 0UL;
            if (valid && PersonalityPart(Plugin.ModConfig.PersonalityRecognition.Value))
            {
                int attacks = _personality.Impact(slot, clientId, ruleNow);
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] personality impact robot {NetworkObjectId} at {ruleNow:F3} slot {slot} client {clientId} attacks {attacks}"));
            }

            bool visible = valid && LastSaw(slot, clientId);
            Type05HitEvidence evidence = Type05Hearing.HitEvidence(depletes, visible);
            string clue = evidence == Type05HitEvidence.None ? "none (depletes)"
                : evidence == Type05HitEvidence.Seen ? "none (seen)"
                : "none (not hearing)";
            if (evidence == Type05HitEvidence.Heard && Type05DamageRules.Hears(State.Phase))
            {
                Vector3 aim = valid && hitter.gameplayCamera != null ? hitter.gameplayCamera.transform.forward : Vector3.zero;
                Type05Point point = Type05Hearing.HitClue(ToPoint(transform.position), aim.x, aim.z);
                Type05Noise noise = Type05NoiseTable.Describe(Type05NoiseSource.Hit, slot, point, false, false);
                Admit(round, valid ? noise.FromClient(clientId) : noise, 0UL);
                clue = FormattableString.Invariant($"({point.X:F2}, {point.Y:F2}, {point.Z:F2})");
            }

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense hit robot {NetworkObjectId} at {ruleNow:F3} slot {slot} client {clientId} hitID {hitID} visible {Flag(visible)} clue {clue}"));
        }
    }
}
