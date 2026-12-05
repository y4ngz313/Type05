using System;
using BepInEx.Logging;
using UnityEngine;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// The scan-node values that differ between creatures. Everything else
    /// <see cref="ScanNodeRepair"/> writes is the same for all of them. Properties, not
    /// fields: a plugin that compiles this file without filling a spec would otherwise get a
    /// never-assigned warning per field.
    /// </summary>
    internal struct ScanNodeSpec
    {
        /// <summary>Prefix of the helper's log lines, written inside square brackets.</summary>
        internal string LogTag { get; set; }

        /// <summary>The name the scanner shows. Read by <see cref="ScanNodeRepair.Ensure"/> only.</summary>
        internal string HeaderText { get; set; }

        /// <summary>Farthest scan distance in metres. Read by <see cref="ScanNodeRepair.Ensure"/> only.</summary>
        internal int MaxRange { get; set; }

        /// <summary>Closest scan distance in metres. Read by <see cref="ScanNodeRepair.Ensure"/> only.</summary>
        internal int MinRange { get; set; }

        /// <summary>Where a node the helper creates sits, relative to the creature root.</summary>
        internal Vector3 LocalPosition { get; set; }

        /// <summary>Also moves a node that already exists to <see cref="LocalPosition"/>, on every call.</summary>
        internal bool RepositionExisting { get; set; }

        /// <summary>Resets the node's local rotation and scale, on every call.</summary>
        internal bool ResetRotationAndScale { get; set; }

        /// <summary>Size of the trigger box the scanner hits, centred on the node.</summary>
        internal Vector3 ColliderSize { get; set; }

        /// <summary>
        /// Gives the node its own kinematic Rigidbody. <c>RaycastHit.transform</c> is the
        /// transform of the attached Rigidbody before it is the collider's, so under a root
        /// that carries a Rigidbody the scanner looks for ScanNodeProperties on the root and
        /// rejects the hit.
        /// </summary>
        internal bool KinematicBody { get; set; }
    }

    /// <summary>
    /// Leaves a creature with exactly one working scan node, the object the right-click
    /// scanner hits. It runs on the prefab asset before registration and again on a live
    /// instance: the node is scannable only on the ScanNode layer and with every object from
    /// it up to the root active, and an inactive ancestor hides it as surely as a wrong layer.
    /// </summary>
    internal static class ScanNodeRepair
    {
        private const string NodeName = "ScanNode";
        private const string LayerName = "ScanNode";
        private const string TagName = "DoNotSet";

        // One line per DLL, not per instance: the layer lookup depends on the loaded tag
        // manager, so repeating it per spawn shows nothing new.
        private static bool _loggedLayer;

        /// <summary>
        /// <see cref="EnsureUnlabelled"/>, then the label: the header and both ranges of
        /// <paramref name="spec"/>, and no sub text.
        /// </summary>
        internal static void Ensure(GameObject root, ScanNodeSpec spec, ManualLogSource log)
        {
            ScanNodeProperties properties = EnsureUnlabelled(root, spec, log, out _);
            properties.headerText = spec.HeaderText;
            properties.subText = string.Empty;
            properties.maxRange = spec.MaxRange;
            properties.minRange = spec.MinRange;
        }

        /// <summary>
        /// Repairs the node and returns its properties with the header, sub text and ranges
        /// untouched, for a caller with its own label rule. <paramref name="created"/> is
        /// true when this call added the properties.
        /// <para>
        /// Of the ScanNodeProperties under <paramref name="root"/>, inactive ones included,
        /// one is kept: one that already has a creatureScanID, then one on an object named
        /// ScanNode, then the first found. Every other one is retired. With none, the root's
        /// direct child ScanNode is used, or created at the spec's position.
        /// </para>
        /// <para>
        /// The kept object is named ScanNode, tagged DoNotSet, put on the ScanNode layer and
        /// activated together with its ancestors up to and including the root. It gets an
        /// enabled trigger box centred on it, and its properties require line of sight and
        /// are of the creature node type. creatureScanID is left alone: DawnLib assigns it
        /// while creating the bestiary entry.
        /// </para>
        /// </summary>
        internal static ScanNodeProperties EnsureUnlabelled(GameObject root, ScanNodeSpec spec, ManualLogSource log, out bool created)
        {
            ScanNodeProperties properties = null;
            ScanNodeProperties[] existingNodes = root.GetComponentsInChildren<ScanNodeProperties>(true);
            for (int i = 0; i < existingNodes.Length; i++)
            {
                ScanNodeProperties candidate = existingNodes[i];
                bool candidateHasDawnId = candidate.creatureScanID >= 0;
                bool currentHasDawnId = properties != null && properties.creatureScanID >= 0;
                bool candidateHasCanonicalName = string.Equals(candidate.gameObject.name, NodeName, StringComparison.Ordinal);
                bool currentHasCanonicalName = properties != null
                    && string.Equals(properties.gameObject.name, NodeName, StringComparison.Ordinal);

                if (properties == null
                    || (candidateHasDawnId && !currentHasDawnId)
                    || (candidateHasDawnId == currentHasDawnId
                        && candidateHasCanonicalName
                        && !currentHasCanonicalName))
                {
                    properties = candidate;
                }
            }

            if (existingNodes.Length > 1)
                log?.LogWarning($"[{spec.LogTag}] Found {existingNodes.Length} scan nodes; retiring every duplicate.");

            for (int i = 0; i < existingNodes.Length; i++)
            {
                if (existingNodes[i] != properties)
                    Retire(existingNodes[i], properties, root);
            }

            Transform scanNode = properties != null ? properties.transform : root.transform.Find(NodeName);
            if (scanNode == null)
            {
                scanNode = new GameObject(NodeName).transform;
                scanNode.SetParent(root.transform, false);
                scanNode.localPosition = spec.LocalPosition;
            }

            if (spec.RepositionExisting)
                scanNode.localPosition = spec.LocalPosition;
            if (spec.ResetRotationAndScale)
            {
                scanNode.localRotation = Quaternion.identity;
                scanNode.localScale = Vector3.one;
            }

            scanNode.gameObject.name = NodeName;
            PrefabPrep.TrySetTag(scanNode.gameObject, TagName);
            PrefabPrep.TrySetLayer(scanNode.gameObject, LayerName);
            for (Transform current = scanNode; current != null; current = current.parent)
            {
                current.gameObject.SetActive(true);
                if (current == root.transform)
                    break;
            }

            if (!_loggedLayer)
            {
                _loggedLayer = true;
                log?.LogInfo($"[{spec.LogTag}] Scan node layer resolved to {scanNode.gameObject.layer} " +
                             $"(NameToLayer(\"{LayerName}\")={LayerMask.NameToLayer(LayerName)}, " +
                             $"fallback {PrefabPrep.ResolveLayerFallback(LayerName)}); " +
                             $"active={scanNode.gameObject.activeInHierarchy}.");
            }

            BoxCollider box = PrefabPrep.GetOrAddComponent<BoxCollider>(scanNode.gameObject);
            box.enabled = true;
            box.isTrigger = true;
            box.center = Vector3.zero;
            box.size = spec.ColliderSize;

            if (spec.KinematicBody)
            {
                Rigidbody scanBody = PrefabPrep.GetOrAddComponent<Rigidbody>(scanNode.gameObject);
                scanBody.isKinematic = true;
                scanBody.useGravity = false;
                scanBody.detectCollisions = true;
            }

            created = properties == null;
            if (created)
                properties = scanNode.gameObject.AddComponent<ScanNodeProperties>();
            properties.requiresLineOfSight = true;
            properties.nodeType = 1;
            return properties;
        }

        /// <summary>
        /// Writes <paramref name="maxRange"/> on every scan node under <paramref name="root"/>,
        /// inactive ones included, over the value the bundle authored. For a creature whose
        /// node comes from its bundle; <see cref="Ensure"/> writes the range of its spec.
        /// </summary>
        internal static void SetMaxRange(GameObject root, int maxRange)
        {
            ScanNodeProperties[] nodes = root.GetComponentsInChildren<ScanNodeProperties>(true);
            for (int i = 0; i < nodes.Length; i++)
                nodes[i].maxRange = maxRange;
        }

        /// <summary>
        /// Removes one extra node. On the root, or on the object of the kept node, only the
        /// component goes. Any other object is switched off with its colliders and destroyed.
        /// </summary>
        private static void Retire(ScanNodeProperties extra, ScanNodeProperties preferred, GameObject root)
        {
            if (extra == null)
                return;

            if (extra.gameObject == root || (preferred != null && extra.gameObject == preferred.gameObject))
            {
                Remove(extra, root);
                return;
            }

            GameObject extraObject = extra.gameObject;
            extraObject.SetActive(false);
            Collider[] colliders = extraObject.GetComponents<Collider>();
            for (int i = 0; i < colliders.Length; i++)
                colliders[i].enabled = false;

            Remove(extraObject, root);
        }

        // A live instance is in a scene and loses the target at the end of the frame. A prefab
        // asset is in none: Unity destroys part of an asset only at once and when told it may.
        private static void Remove(UnityEngine.Object target, GameObject root)
        {
            if (root.scene.IsValid())
                UnityEngine.Object.Destroy(target);
            else
                UnityEngine.Object.DestroyImmediate(target, true);
        }
    }
}
