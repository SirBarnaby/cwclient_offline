using System;
using System.Reflection;
using System.Reflection.Emit;

namespace CW.Bots.Core
{
    /// <summary>
    /// A field read through a small compiled accessor instead of reflection. The bots read a few
    /// dozen game fields per bot per frame; reflection makes each read several times slower than
    /// it needs to be. Used exactly like a FieldInfo (GetValue / SetValue), and it quietly goes
    /// back to plain reflection if the runtime will not compile or run the accessor.
    /// </summary>
    public sealed class FastField
    {
        private readonly FieldInfo _field;
        private Func<object, object> _get;
        private Action<object, object> _set;

        /// <summary>Reads done through the compiled accessor (for the performance report).</summary>
        public static long FastReads;
        /// <summary>Accessors that had to fall back to reflection.</summary>
        public static int Fallbacks;
        /// <summary>Switch off to compare against plain reflection.</summary>
        public static bool Enabled = true;

        private FastField(FieldInfo field)
        {
            _field = field;
            if (!Enabled || field.IsLiteral) return;
            try
            {
                _get = BuildGetter(field);
                if (!field.IsInitOnly && !field.IsLiteral && !field.DeclaringType.IsValueType) _set = BuildSetter(field);
            }
            catch (Exception)
            {
                _get = null;
                _set = null;
                Fallbacks++;
            }
        }

        public static implicit operator FastField(FieldInfo field) { return field == null ? null : new FastField(field); }

        public FieldInfo Field { get { return _field; } }
        public bool IsFast { get { return _get != null; } }

        public object GetValue(object target)
        {
            var get = _get;
            if (get != null)
            {
                try { FastReads++; return get(target); }
                catch (InvalidProgramException) { GiveUp(); }
                catch (MemberAccessException) { GiveUp(); }
                catch (TypeLoadException) { GiveUp(); }
                catch (NotSupportedException) { GiveUp(); }
            }
            return _field.GetValue(target);
        }

        public void SetValue(object target, object value)
        {
            var set = _set;
            if (set != null)
            {
                try { set(target, value); return; }
                catch (InvalidProgramException) { GiveUp(); }
                catch (MemberAccessException) { GiveUp(); }
                catch (TypeLoadException) { GiveUp(); }
                catch (NotSupportedException) { GiveUp(); }
            }
            _field.SetValue(target, value);
        }

        private void GiveUp()
        {
            if (_get != null || _set != null) Fallbacks++;
            _get = null;
            _set = null;
        }

        private static Func<object, object> BuildGetter(FieldInfo f)
        {
            var dm = new DynamicMethod("get_" + f.Name, typeof(object), new[] { typeof(object) }, f.DeclaringType, true);
            var il = dm.GetILGenerator();
            if (f.IsStatic) il.Emit(OpCodes.Ldsfld, f);
            else
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(f.DeclaringType.IsValueType ? OpCodes.Unbox : OpCodes.Castclass, f.DeclaringType);
                il.Emit(OpCodes.Ldfld, f);
            }
            if (f.FieldType.IsValueType) il.Emit(OpCodes.Box, f.FieldType);
            il.Emit(OpCodes.Ret);
            return (Func<object, object>)dm.CreateDelegate(typeof(Func<object, object>));
        }

        private static Action<object, object> BuildSetter(FieldInfo f)
        {
            var dm = new DynamicMethod("set_" + f.Name, typeof(void), new[] { typeof(object), typeof(object) }, f.DeclaringType, true);
            var il = dm.GetILGenerator();
            if (!f.IsStatic)
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, f.DeclaringType);
            }
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(f.FieldType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, f.FieldType);
            il.Emit(f.IsStatic ? OpCodes.Stsfld : OpCodes.Stfld, f);
            il.Emit(OpCodes.Ret);
            return (Action<object, object>)dm.CreateDelegate(typeof(Action<object, object>));
        }
    }
}
