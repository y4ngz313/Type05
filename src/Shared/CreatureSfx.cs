using UnityEngine;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Sound wiring for vanilla's base <see cref="EnemyAI"/> paths. The runtime
    /// <see cref="EnemyType"/> starts with every clip null, and vanilla plays some of
    /// them without a null check: <c>SetEnemyStunned</c> plays <c>stunSFX</c>,
    /// <c>KillEnemy</c> plays <c>dieSFX</c>, and <c>HitEnemy</c> plays
    /// <c>hitEnemyVoiceSFX</c> whenever <c>hitBodySFX</c> is set. A creature without a
    /// suitable clip gets <see cref="Silent"/> instead, so those one-shots never log a
    /// null-clip error.
    /// </summary>
    internal static class CreatureSfx
    {
        private static AudioClip _silent;

        /// <summary>
        /// A shared one-sample silent clip, created on first use and kept across scene
        /// unloads.
        /// </summary>
        internal static AudioClip Silent
        {
            get
            {
                if (_silent == null)
                {
                    _silent = AudioClip.Create("Y4NGZSilentSfx", 1, 1, 44100, false);
                    _silent.SetData(new float[1], 0);
                    _silent.hideFlags = HideFlags.DontUnloadUnusedAsset;
                }

                return _silent;
            }
        }

        /// <summary>
        /// Sets the stun, hit and death clips on <paramref name="enemyType"/> and
        /// <c>dieSFX</c> on the prefab's <paramref name="ai"/>. Pass null for an event the
        /// creature has no suitable clip for, or whose sound its AI already plays itself;
        /// that event then plays <see cref="Silent"/>. <c>hitBodySFX</c> stays null unless
        /// a hit voice is given: base <c>HitEnemy</c> skips both hit one-shots when it is
        /// null, and plays it on <c>creatureSFX</c> without a null check when it is set.
        /// </summary>
        internal static void Apply(
            EnemyType enemyType,
            EnemyAI ai,
            AudioClip stun = null,
            AudioClip hitVoice = null,
            AudioClip death = null)
        {
            AudioClip silent = Silent;
            enemyType.stunSFX = stun != null ? stun : silent;
            enemyType.hitBodySFX = hitVoice != null ? silent : null;
            enemyType.hitEnemyVoiceSFX = hitVoice != null ? hitVoice : silent;
            enemyType.deathSFX = death != null ? death : silent;
            if (ai != null)
                ai.dieSFX = enemyType.deathSFX;
        }
    }
}
