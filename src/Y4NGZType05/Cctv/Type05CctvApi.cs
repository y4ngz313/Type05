using System;
using System.Reflection;

namespace Y4NGZType05
{
    /// <summary>
    /// The LethalCCTV moving-feed calls the TYPE-05 CCTV bridge makes, bound once as typed delegates. Lookup reads them by
    /// reflection from the API type, each by name, public and static, with exactly the parameter and return types of its
    /// delegate. TTransform stands for Unity's Transform, so the lookup and the bind run without the game.
    /// </summary>
    internal sealed class Type05CctvApi<TTransform> where TTransform : class
    {
        public readonly Func<TTransform, string, string, int> Register;
        public readonly Func<int, TTransform, bool> SetRoot;
        public readonly Func<int, string, string, bool> SetStatus;
        public readonly Func<int, TTransform, float, bool> SetTarget;
        public readonly Func<int, bool> ClearTarget;
        public readonly Func<int, bool, bool> SetSignalLost;
        public readonly Func<int, bool> Unregister;

        private Type05CctvApi(MethodInfo register, MethodInfo setRoot, MethodInfo setStatus, MethodInfo setTarget,
            MethodInfo clearTarget, MethodInfo setSignalLost, MethodInfo unregister)
        {
            Register = Bind<Func<TTransform, string, string, int>>(register);
            SetRoot = Bind<Func<int, TTransform, bool>>(setRoot);
            SetStatus = Bind<Func<int, string, string, bool>>(setStatus);
            SetTarget = Bind<Func<int, TTransform, float, bool>>(setTarget);
            ClearTarget = Bind<Func<int, bool>>(clearTarget);
            SetSignalLost = Bind<Func<int, bool, bool>>(setSignalLost);
            Unregister = Bind<Func<int, bool>>(unregister);
        }

        /// <summary>
        /// The calls on api, or null with the reason: absent (LethalCCTV is not loaded), type (it has no API type) or
        /// "method Name" for the first call that is missing or has another shape.
        /// </summary>
        internal static string Lookup(bool loaded, Type api, out Type05CctvApi<TTransform> calls)
        {
            calls = null;
            if (!loaded)
                return "absent";
            if (api == null)
                return "type";

            MethodInfo[] methods = api.GetMethods(BindingFlags.Public | BindingFlags.Static);
            Type transform = typeof(TTransform);
            MethodInfo register = Find(methods, nameof(Register), typeof(int), new[] { transform, typeof(string), typeof(string) });
            MethodInfo setRoot = Find(methods, nameof(SetRoot), typeof(bool), new[] { typeof(int), transform });
            MethodInfo setStatus = Find(methods, nameof(SetStatus), typeof(bool), new[] { typeof(int), typeof(string), typeof(string) });
            MethodInfo setTarget = Find(methods, nameof(SetTarget), typeof(bool), new[] { typeof(int), transform, typeof(float) });
            MethodInfo clearTarget = Find(methods, nameof(ClearTarget), typeof(bool), new[] { typeof(int) });
            MethodInfo setSignalLost = Find(methods, nameof(SetSignalLost), typeof(bool), new[] { typeof(int), typeof(bool) });
            MethodInfo unregister = Find(methods, nameof(Unregister), typeof(bool), new[] { typeof(int) });
            string missing = register == null ? nameof(Register)
                : setRoot == null ? nameof(SetRoot)
                : setStatus == null ? nameof(SetStatus)
                : setTarget == null ? nameof(SetTarget)
                : clearTarget == null ? nameof(ClearTarget)
                : setSignalLost == null ? nameof(SetSignalLost)
                : unregister == null ? nameof(Unregister)
                : null;
            if (missing != null)
                return "method " + missing;

            calls = new Type05CctvApi<TTransform>(register, setRoot, setStatus, setTarget, clearTarget, setSignalLost, unregister);
            return null;
        }

        // The non-generic method named name whose return type and parameter types are exactly these; a looser overload
        // (an object parameter, a by-ref one) never matches.
        private static MethodInfo Find(MethodInfo[] methods, string name, Type returnType, Type[] parameters)
        {
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo method = methods[i];
                if (method.Name != name || method.ReturnType != returnType || method.IsGenericMethodDefinition)
                    continue;

                ParameterInfo[] actual = method.GetParameters();
                if (actual.Length != parameters.Length)
                    continue;

                bool same = true;
                for (int p = 0; p < actual.Length && same; p++)
                    same = actual[p].ParameterType == parameters[p];
                if (same)
                    return method;
            }

            return null;
        }

        private static TDelegate Bind<TDelegate>(MethodInfo method) where TDelegate : Delegate =>
            (TDelegate)Delegate.CreateDelegate(typeof(TDelegate), method);
    }
}
