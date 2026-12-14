using System;
using System.Reflection;

namespace Y4NGZMonsters.Shared.Possession
{
    /// <summary>The input bits of Y4NGZCore's ExternalPossessionInputFlags (protocol 1).</summary>
    internal static class ExternalPossessionInput
    {
        internal const int Sprint = 1 << 0;
        internal const int PrimaryAttack = 1 << 1;
        internal const int SecondaryAbility = 1 << 2;
        internal const int SpecialAbility = 1 << 3;
        internal const int Jump = 1 << 4;
        internal const int Crouch = 1 << 5;
        internal const int Release = 1 << 6;

        internal static bool Has(int flags, int flag) => (flags & flag) != 0;
    }

    // Signatures identical to Y4NGZCore's handler delegates, so each converts to Core's type at registration.
    internal delegate void PossessionStartHandler(object enemy, ulong enemyNetId, ulong controllerClientId, float serverNow);
    internal delegate void PossessionTickHandler(object enemy, ulong enemyNetId, ulong controllerClientId,
        float moveX, float moveY, float lookYaw, float lookPitch, int inputFlags, int auxAction, bool allowLethal, float serverNow, float dt);
    internal delegate void PossessionEnemyHandler(object enemy, ulong enemyNetId);
    internal delegate bool PossessionEnemyPredicate(object enemy, ulong enemyNetId);
    internal delegate bool PossessionEligibilityHandler(object enemy);
    internal delegate bool PossessionContactAttackHandler(object enemy, bool isAttackArmed, bool allowLethal);
    internal delegate void PossessionClientLeaseHandler(object enemy, ulong enemyNetId, bool active);
    internal delegate bool PossessionCameraOverrideHandler(object enemy, out float pivotX, out float pivotY,
        out float pivotZ, out float pivotHeightOffset, out float desiredDistance, out bool snapImmediate);
    internal delegate int PossessionHudTipsHandler(object enemy, string primaryKey, string secondaryKey, string specialKey,
        string jumpKey, string freeLookKey, string leaveKey, string[] tipsBuffer, out int unaffordableMask);
    internal delegate int PossessionGhostOutlinesHandler(object enemy, object[] rootsBuffer, out int outlineChannel);

    /// <summary>
    /// One creature's driver, field for field the options of Y4NGZCore's ExternalPossessionDriverDescriptor.
    /// Unset handlers stay null and unset options keep Core's defaults.
    /// </summary>
    internal sealed class ExternalPossessionDriver
    {
        internal string EnemyTypeName { get; set; }
        internal string DisplayName { get; set; }
        internal PossessionTickHandler OnPossessionTick { get; set; }
        internal bool UsesGatedVanillaContactAttack { get; set; }
        internal bool AllowsAutomaticVanillaContactAttack { get; set; }
        internal bool SupportsIdleTurnInPlace { get; set; }
        internal float IdleTurnAngularSpeedDegPerSec { get; set; }
        internal bool SuppressVanillaDoAIInterval { get; set; } = true;
        internal bool SuppressVanillaUpdate { get; set; }
        internal float DefaultOrbitDistance { get; set; }
        internal float DefaultPivotHeight { get; set; }
        internal PossessionEligibilityHandler CanPossess { get; set; }
        internal PossessionStartHandler OnPossessionStart { get; set; }
        internal PossessionEnemyHandler OnLateUpdate { get; set; }
        internal PossessionEnemyHandler OnPossessionEnd { get; set; }
        internal PossessionEnemyPredicate SuspendOffNavMeshRelease { get; set; }
        internal PossessionEnemyPredicate SuspendSpecialAnimationRelease { get; set; }
        internal PossessionEnemyPredicate DeferAgentRestoreOnRelease { get; set; }
        internal PossessionContactAttackHandler AllowVanillaContactAttackOnClient { get; set; }
        internal PossessionClientLeaseHandler OnClientLeaseChanged { get; set; }
        internal PossessionCameraOverrideHandler TryGetCameraOverride { get; set; }
        internal PossessionHudTipsHandler BuildHudTips { get; set; }
        internal PossessionGhostOutlinesHandler CollectGhostOutlineTargets { get; set; }

        /// <summary>The value for a descriptor constructor parameter, by its name; false for a name this protocol does not know.</summary>
        internal bool TryGetOption(string parameterName, out object value)
        {
            switch (parameterName)
            {
                case "enemyTypeName": value = EnemyTypeName; return true;
                case "displayName": value = DisplayName; return true;
                case "onPossessionTick": value = OnPossessionTick; return true;
                case "usesGatedVanillaContactAttack": value = UsesGatedVanillaContactAttack; return true;
                case "allowsAutomaticVanillaContactAttack": value = AllowsAutomaticVanillaContactAttack; return true;
                case "supportsIdleTurnInPlace": value = SupportsIdleTurnInPlace; return true;
                case "idleTurnAngularSpeedDegPerSec": value = IdleTurnAngularSpeedDegPerSec; return true;
                case "suppressVanillaDoAIInterval": value = SuppressVanillaDoAIInterval; return true;
                case "suppressVanillaUpdate": value = SuppressVanillaUpdate; return true;
                case "defaultOrbitDistance": value = DefaultOrbitDistance; return true;
                case "defaultPivotHeight": value = DefaultPivotHeight; return true;
                case "canPossess": value = CanPossess; return true;
                case "onPossessionStart": value = OnPossessionStart; return true;
                case "onLateUpdate": value = OnLateUpdate; return true;
                case "onPossessionEnd": value = OnPossessionEnd; return true;
                case "suspendOffNavMeshRelease": value = SuspendOffNavMeshRelease; return true;
                case "suspendSpecialAnimationRelease": value = SuspendSpecialAnimationRelease; return true;
                case "deferAgentRestoreOnRelease": value = DeferAgentRestoreOnRelease; return true;
                case "allowVanillaContactAttackOnClient": value = AllowVanillaContactAttackOnClient; return true;
                case "onClientLeaseChanged": value = OnClientLeaseChanged; return true;
                case "tryGetCameraOverride": value = TryGetCameraOverride; return true;
                case "buildHudTips": value = BuildHudTips; return true;
                case "collectGhostOutlineTargets": value = CollectGhostOutlineTargets; return true;
                default: value = null; return false;
            }
        }
    }

    /// <summary>
    /// Registers a creature's possession driver with Y4NGZCore's ExternalPossessionRegistry (protocol 1)
    /// without a compile-time Core reference. The registry, its descriptor and the five host services are
    /// bound by reflection once per DLL; a missing or older Core logs once and every call is a no-op.
    /// </summary>
    internal static class ExternalPossessionRegistrar
    {
        internal const int RequiredProtocolVersion = 1;
        internal const string CoreAssemblyName = "Y4NGZCore";
        internal const string RegistryTypeName = "Y4NGZCore.Modules.Possession.ExternalPossessionRegistry";
        internal const string DescriptorTypeName = "Y4NGZCore.Modules.Possession.ExternalPossessionDriverDescriptor";

        private static bool _bindAttempted;
        private static ConstructorInfo _descriptorConstructor;
        private static MethodInfo _register;
        private static Func<string, bool> _unregister;
        private static Action<ulong, float, float> _armContactAttack;
        private static Action<ulong> _disarmContactAttack;
        private static Func<ulong, float, bool> _isContactAttackArmed;
        private static Func<ulong, bool> _isEnemyPossessed;
        private static Action<ulong> _requestRelease;
        private static Action<string> _info = _ => { };
        private static Action<string> _warn = _ => { };

        /// <summary>The registry was found at protocol 1 with every member this registrar calls.</summary>
        internal static bool IsBound => _register != null;

        /// <summary>
        /// Registers <paramref name="driver"/>, binding Core on the first call. False, after one log line
        /// for the whole DLL, when Core is absent, older or incompatible, or the registry refuses it.
        /// </summary>
        internal static bool TryRegister(ExternalPossessionDriver driver, Action<string> info, Action<string> warn)
        {
            if (info != null) _info = info;
            if (warn != null) _warn = warn;
            if (driver == null || !EnsureBound())
                return false;

            try
            {
                object descriptor = BuildDescriptor(driver);
                if (descriptor == null)
                    return false;

                bool registered = _register.Invoke(null, new[] { descriptor }) is bool accepted && accepted;
                if (registered)
                    _info($"Registered the {driver.DisplayName} possession driver with Y4NGZCore (protocol {RequiredProtocolVersion}).");
                else
                    _warn($"Y4NGZCore refused the {driver.DisplayName} possession driver.");
                return registered;
            }
            catch (Exception ex)
            {
                Exception cause = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                _warn($"Registering the {driver.DisplayName} possession driver failed ({cause.GetType().Name}: {cause.Message}).");
                return false;
            }
        }

        internal static bool TryUnregister(string enemyTypeName)
        {
            Func<string, bool> unregister = _unregister;
            if (unregister == null || string.IsNullOrEmpty(enemyTypeName))
                return false;

            try
            {
                return unregister(enemyTypeName);
            }
            catch (Exception ex)
            {
                _warn($"Unregistering the {enemyTypeName} possession driver failed ({ex.GetType().Name}: {ex.Message}).");
                return false;
            }
        }

        // Core's host services: each forwards to Afterlife's bridge when one is bound and is a no-op otherwise.
        internal static void ArmContactAttack(ulong enemyNetId, float durationSeconds, float serverNow) =>
            _armContactAttack?.Invoke(enemyNetId, durationSeconds, serverNow);

        internal static void DisarmContactAttack(ulong enemyNetId) => _disarmContactAttack?.Invoke(enemyNetId);

        internal static bool IsContactAttackArmed(ulong enemyNetId, float serverNow) =>
            _isContactAttackArmed != null && _isContactAttackArmed(enemyNetId, serverNow);

        internal static bool IsEnemyPossessed(ulong enemyNetId) => _isEnemyPossessed != null && _isEnemyPossessed(enemyNetId);

        internal static void RequestRelease(ulong enemyNetId) => _requestRelease?.Invoke(enemyNetId);

        /// <summary>Binds against the given types; a null <paramref name="registryType"/> stands for an absent Core.</summary>
        internal static void BindForTests(Type registryType, Type descriptorType, Action<string> info, Action<string> warn)
        {
            ResetForTests();
            _info = info ?? (_ => { });
            _warn = warn ?? (_ => { });
            _bindAttempted = true;
            Bind(registryType, descriptorType);
        }

        /// <summary>Forgets the binding; the next registration looks Core up again.</summary>
        internal static void ResetForTests()
        {
            _bindAttempted = false;
            ClearBinding();
            _info = _ => { };
            _warn = _ => { };
        }

        private static bool EnsureBound()
        {
            if (!_bindAttempted)
            {
                _bindAttempted = true;
                Bind(FindType(RegistryTypeName), FindType(DescriptorTypeName));
            }

            return IsBound;
        }

        private static void Bind(Type registryType, Type descriptorType)
        {
            if (registryType == null || descriptorType == null)
            {
                _info("Y4NGZCore ExternalPossessionRegistry not found (Core older than 1.0.20 or absent); Afterlife possession is unavailable for this creature.");
                return;
            }

            try
            {
                FieldInfo protocolField = registryType.GetField("ProtocolVersion", BindingFlags.Public | BindingFlags.Static);
                int protocol = protocolField != null && protocolField.GetValue(null) is int value ? value : -1;
                if (protocol != RequiredProtocolVersion)
                {
                    _warn($"Y4NGZCore ExternalPossessionRegistry protocol {protocol}, needs {RequiredProtocolVersion}; Afterlife possession is unavailable for this creature.");
                    return;
                }

                ConstructorInfo constructor = FindDescriptorConstructor(descriptorType);
                MethodInfo register = FindStatic(registryType, "Register", descriptorType);
                MethodInfo unregister = FindStatic(registryType, "Unregister", typeof(string));
                MethodInfo arm = FindStatic(registryType, "ArmContactAttack", typeof(ulong), typeof(float), typeof(float));
                MethodInfo disarm = FindStatic(registryType, "DisarmContactAttack", typeof(ulong));
                MethodInfo isArmed = FindStatic(registryType, "IsContactAttackArmed", typeof(ulong), typeof(float));
                MethodInfo isPossessed = FindStatic(registryType, "IsEnemyPossessed", typeof(ulong));
                MethodInfo release = FindStatic(registryType, "RequestRelease", typeof(ulong));
                if (constructor == null || register == null || register.ReturnType != typeof(bool) || unregister == null
                    || arm == null || disarm == null || isArmed == null || isPossessed == null || release == null)
                {
                    _warn("Y4NGZCore ExternalPossessionRegistry is missing a member this creature needs; Afterlife possession is unavailable for this creature.");
                    return;
                }

                var boundUnregister = (Func<string, bool>)Delegate.CreateDelegate(typeof(Func<string, bool>), unregister);
                var boundArm = (Action<ulong, float, float>)Delegate.CreateDelegate(typeof(Action<ulong, float, float>), arm);
                var boundDisarm = (Action<ulong>)Delegate.CreateDelegate(typeof(Action<ulong>), disarm);
                var boundIsArmed = (Func<ulong, float, bool>)Delegate.CreateDelegate(typeof(Func<ulong, float, bool>), isArmed);
                var boundIsPossessed = (Func<ulong, bool>)Delegate.CreateDelegate(typeof(Func<ulong, bool>), isPossessed);
                var boundRelease = (Action<ulong>)Delegate.CreateDelegate(typeof(Action<ulong>), release);

                _descriptorConstructor = constructor;
                _unregister = boundUnregister;
                _armContactAttack = boundArm;
                _disarmContactAttack = boundDisarm;
                _isContactAttackArmed = boundIsArmed;
                _isEnemyPossessed = boundIsPossessed;
                _requestRelease = boundRelease;
                _register = register;
            }
            catch (Exception ex)
            {
                ClearBinding();
                _warn($"Binding Y4NGZCore ExternalPossessionRegistry failed ({ex.GetType().Name}: {ex.Message}); Afterlife possession is unavailable for this creature.");
            }
        }

        // The constructor whose leading parameters are (string enemyTypeName, string displayName, tick handler).
        private static ConstructorInfo FindDescriptorConstructor(Type descriptorType)
        {
            ConstructorInfo[] constructors = descriptorType.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i < constructors.Length; i++)
            {
                ParameterInfo[] parameters = constructors[i].GetParameters();
                if (parameters.Length >= 3
                    && parameters[0].ParameterType == typeof(string) && parameters[0].Name == "enemyTypeName"
                    && parameters[1].ParameterType == typeof(string) && parameters[1].Name == "displayName"
                    && typeof(Delegate).IsAssignableFrom(parameters[2].ParameterType) && parameters[2].Name == "onPossessionTick")
                {
                    return constructors[i];
                }
            }

            return null;
        }

        // Every parameter by name; a handler converts to Core's delegate type and a name this protocol does
        // not know takes the constructor's own default, or fails the registration when it has none.
        private static object BuildDescriptor(ExternalPossessionDriver driver)
        {
            ParameterInfo[] parameters = _descriptorConstructor.GetParameters();
            object[] arguments = new object[parameters.Length];
            for (int i = 0; i < parameters.Length; i++)
            {
                ParameterInfo parameter = parameters[i];
                if (!driver.TryGetOption(parameter.Name, out object value))
                {
                    if (!parameter.HasDefaultValue)
                    {
                        _warn($"Y4NGZCore's possession descriptor needs '{parameter.Name}', which this creature does not supply; Afterlife possession is unavailable for it.");
                        return null;
                    }

                    arguments[i] = parameter.DefaultValue;
                    continue;
                }

                if (value is Delegate handler)
                {
                    Delegate converted = ConvertHandler(handler, parameter.ParameterType);
                    if (converted == null)
                    {
                        _warn($"The {driver.DisplayName} '{parameter.Name}' handler does not match Y4NGZCore's {parameter.ParameterType.Name}; Afterlife possession is unavailable for it.");
                        return null;
                    }

                    arguments[i] = converted;
                }
                else
                {
                    arguments[i] = value;
                }
            }

            return _descriptorConstructor.Invoke(arguments);
        }

        /// <summary>The same method as a delegate of <paramref name="delegateType"/>; null when the signatures differ.</summary>
        internal static Delegate ConvertHandler(Delegate handler, Type delegateType)
        {
            if (handler == null || delegateType == null || !typeof(Delegate).IsAssignableFrom(delegateType))
                return null;
            if (delegateType.IsInstanceOfType(handler))
                return handler;
            if (handler.GetInvocationList().Length != 1)
                return null;

            MethodInfo method = handler.Method;
            return method.IsStatic && handler.Target == null
                ? Delegate.CreateDelegate(delegateType, method, throwOnBindFailure: false)
                : Delegate.CreateDelegate(delegateType, handler.Target, method, throwOnBindFailure: false);
        }

        private static MethodInfo FindStatic(Type type, string name, params Type[] parameterTypes) =>
            type.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, parameterTypes, null);

        private static Type FindType(string fullName)
        {
            Type direct;
            try
            {
                direct = Type.GetType(fullName + ", " + CoreAssemblyName, throwOnError: false);
            }
            catch (Exception)
            {
                direct = null;
            }

            if (direct != null)
                return direct;

            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!string.Equals(assembly.GetName().Name, CoreAssemblyName, StringComparison.Ordinal))
                    continue;
                Type found = assembly.GetType(fullName, throwOnError: false);
                if (found != null)
                    return found;
            }

            return null;
        }

        private static void ClearBinding()
        {
            _descriptorConstructor = null;
            _register = null;
            _unregister = null;
            _armContactAttack = null;
            _disarmContactAttack = null;
            _isContactAttackArmed = null;
            _isEnemyPossessed = null;
            _requestRelease = null;
        }
    }
}
