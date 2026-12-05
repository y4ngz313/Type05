using System;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using BepInEx.Logging;
using Unity.Netcode;
using UnityEngine;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Completes a creature prefab after its bundle loads: the parts the bundle does not
    /// ship, a network hash no other prefab shares, and tags and layers by name. It runs on
    /// the prefab asset before registration, so every machine prepares the same prefab and
    /// every spawned instance inherits the result.
    /// </summary>
    internal static class PrefabPrep
    {
        internal static T GetOrAddComponent<T>(GameObject target) where T : Component
        {
            T component = target.GetComponent<T>();
            return component != null ? component : target.AddComponent<T>();
        }

        /// <summary>
        /// The first transform named <paramref name="name"/>, depth first, starting with
        /// <paramref name="parent"/> itself. Null when there is none or the parent is null.
        /// Names match exactly unless <paramref name="ignoreCase"/> is set.
        /// </summary>
        internal static Transform FindChildRecursive(Transform parent, string name, bool ignoreCase = false)
        {
            if (parent == null)
                return null;

            StringComparison comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (string.Equals(parent.name, name, comparison))
                return parent;

            for (int i = 0; i < parent.childCount; i++)
            {
                Transform found = FindChildRecursive(parent.GetChild(i), name, ignoreCase);
                if (found != null)
                    return found;
            }

            return null;
        }

        /// <summary>
        /// Writes a <c>GlobalObjectIdHash</c> derived from <paramref name="seed"/> to the
        /// prefab's NetworkObject, adding the NetworkObject when the bundle ships none.
        /// Prefabs built headless all carry the same default hash and Netcode tells network
        /// prefabs apart by it, so two creatures would collide. Host and clients must
        /// compute the same value: a shipped creature's seed never changes. Returns false,
        /// after one warning, when the hash could not be written.
        /// </summary>
        internal static bool AssignNetworkHash(GameObject prefab, string seed, ManualLogSource log)
        {
            try
            {
                NetworkObject networkObject = GetOrAddComponent<NetworkObject>(prefab);

                uint hash;
                using (MD5 md5 = MD5.Create())
                    hash = BitConverter.ToUInt32(md5.ComputeHash(Encoding.UTF8.GetBytes(seed)), 0);

                // A field in the Netcode version the game ships; the property and its backing
                // field cover a version that declares it as an auto-property.
                const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                PropertyInfo property = typeof(NetworkObject).GetProperty("GlobalObjectIdHash", AnyInstance);
                if (property != null && property.CanWrite)
                {
                    property.SetValue(networkObject, hash);
                    return true;
                }

                FieldInfo field = typeof(NetworkObject).GetField("GlobalObjectIdHash", AnyInstance)
                    ?? typeof(NetworkObject).GetField("<GlobalObjectIdHash>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
                if (field == null)
                {
                    log?.LogWarning($"[NetworkHash] NetworkObject has no writable GlobalObjectIdHash; the hash for '{seed}' was not assigned.");
                    return false;
                }

                field.SetValue(networkObject, hash);
                return true;
            }
            catch (Exception e)
            {
                log?.LogWarning($"[NetworkHash] Could not assign the hash for '{seed}': {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// Sets <paramref name="target"/>'s tag. Unity throws on a tag the game does not
        /// define; the object then keeps its tag, and <paramref name="log"/>, when given,
        /// gets one warning.
        /// </summary>
        internal static void TrySetTag(GameObject target, string tag, ManualLogSource log = null)
        {
            try
            {
                target.tag = tag;
            }
            catch (Exception e)
            {
                log?.LogWarning($"[Tag] Tag '{tag}' is unavailable for '{(target != null ? target.name : "null")}': {e.Message}");
            }
        }

        /// <summary>
        /// Puts <paramref name="target"/> on the layer <paramref name="layerName"/>.
        /// <c>LayerMask.NameToLayer</c> returns -1 in some loads: the layer exists by index
        /// but not under that name in the tag manager the bundle sees. A plain lookup then
        /// leaves a scan node on Default, where the scanner never sees it. So the name
        /// lookup wins whenever it resolves and <see cref="ResolveLayerFallback"/> covers
        /// only the -1 case. A name neither resolves leaves the object on its layer, and
        /// <paramref name="log"/>, when given, gets one warning; ScanNode and Enemies always
        /// resolve.
        /// </summary>
        internal static void TrySetLayer(GameObject target, string layerName, ManualLogSource log = null)
        {
            if (target == null)
                return;

            int layer = LayerMask.NameToLayer(layerName);
            if (layer < 0)
                layer = ResolveLayerFallback(layerName);

            if (layer >= 0 && layer <= 31)
                target.layer = layer;
            else
                log?.LogWarning($"[Layer] Layer '{layerName}' unresolved; '{target.name}' stays on layer {target.layer}.");
        }

        /// <summary>
        /// The vanilla Lethal Company index of a layer whose name lookup failed: ScanNode is
        /// 22 (the HUD scan mask is 1 &lt;&lt; 22), Enemies is 19. -1 for any other name.
        /// </summary>
        internal static int ResolveLayerFallback(string layerName)
        {
            if (string.Equals(layerName, "ScanNode", StringComparison.OrdinalIgnoreCase))
                return 22;
            if (string.Equals(layerName, "Enemies", StringComparison.OrdinalIgnoreCase))
                return 19;
            return -1;
        }

        /// <summary>
        /// The AudioSource on the child <paramref name="childName"/> directly under
        /// <paramref name="parent"/>: 3D, silent until played, full volume within 2 m and
        /// heard out to 35 m. A missing child is created at
        /// <paramref name="localPosition"/>; an existing one keeps the bundle's placement. A
        /// missing source is added. The four settings are written on every call, also over a
        /// source the bundle authored.
        /// </summary>
        internal static AudioSource GetOrCreateAudioSource(Transform parent, string childName, Vector3 localPosition)
        {
            Transform child = parent.Find(childName);
            if (child == null)
            {
                child = new GameObject(childName).transform;
                child.SetParent(parent, false);
                child.localPosition = localPosition;
            }

            AudioSource source = GetOrAddComponent<AudioSource>(child.gameObject);
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.minDistance = 2f;
            source.maxDistance = 35f;
            return source;
        }
    }
}
