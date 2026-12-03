using Mod.LowLevel;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using lua = Mod.Lua.LuaLib;

namespace Mod.Lua
{
    public static partial class LuaLib
    {
        public static void PushObject(this lua.State l, object obj, ILuaTypeHandler handler)
        {
            bool shouldCache = (obj?.GetType() ?? typeof(object)) == handler.T;
            LuaObjectPool pool = null;
            if (shouldCache && (pool = LuaGlobalAttachment.Get(l).ObjectPool).TryPushPooled(l, obj) != IntPtr.Zero)
            {
                return;
            }
            else
            {
                l.PushUserData(obj, handler);
                if (shouldCache)
                { // if we PushObject with an interface or base-class handler, we should not reg to cache!
                    pool.Reg(l, obj, -1);
                }
            }
        }
        public static void PushObject(this lua.State l, object obj)
        {
            var handler = LuaTypeHandler.Get(obj?.GetType() ?? typeof(object));
            l.PushObject(obj, handler);
        }
        public static void PushUserData<T>(this lua.State l, T value)
        {
            var handler = LuaTypeHandler.Get(typeof(T));
            if (handler.IsBlittable ?? UnsafeEx.IsBlittable<T>())
            {
                l.PushBlittable(value, handler);
            }
            else
            {
                l.PushObject((object)value, handler);
            }
        }

        private delegate void PushPrimitive(lua.State l, ref byte addr);
        private static readonly Dictionary<Type, PushPrimitive> _PushPrimitiveDelegates = new Dictionary<Type, PushPrimitive>()
        {
            { typeof(byte), (lua.State l, ref byte addr) => l.pushinteger(addr) },
            { typeof(sbyte), (lua.State l, ref byte addr) => l.pushinteger(Ref.ConvertRef<byte, sbyte>(ref addr)) },
            { typeof(short), (lua.State l, ref byte addr) => l.pushinteger(Ref.ConvertRef<byte, short>(ref addr)) },
            { typeof(ushort), (lua.State l, ref byte addr) => l.pushinteger(Ref.ConvertRef<byte, ushort>(ref addr)) },
            { typeof(int), (lua.State l, ref byte addr) => l.pushinteger(Ref.ConvertRef<byte, int>(ref addr)) },
            { typeof(uint), (lua.State l, ref byte addr) => l.pushinteger(Ref.ConvertRef<byte, uint>(ref addr)) },
            { typeof(long), (lua.State l, ref byte addr) => l.pushinteger(Ref.ConvertRef<byte, long>(ref addr)) },
            { typeof(ulong), (lua.State l, ref byte addr) => l.pushinteger(Ref.ConvertRef<byte, long>(ref addr)) },
            { typeof(float), (lua.State l, ref byte addr) => l.pushnumber(Ref.ConvertRef<byte, float>(ref addr)) },
            { typeof(double), (lua.State l, ref byte addr) => l.pushnumber(Ref.ConvertRef<byte, double>(ref addr)) },

            { typeof(bool), (lua.State l, ref byte addr) => l.pushboolean(Ref.ConvertRef<byte, bool>(ref addr)) },

            { typeof(IntPtr), (lua.State l, ref byte addr) => l.pushlightuserdata(Ref.ConvertRef<byte, IntPtr>(ref addr)) },
            { typeof(UIntPtr), (lua.State l, ref byte addr) => l.pushlightuserdata(Ref.ConvertRef<byte, IntPtr>(ref addr)) },

            { typeof(string), (lua.State l, ref byte addr) =>
                {
                    string str = Ref.ConvertRef<byte, string>(ref addr);
                    if (str == null) l.pushnil();
                    else l.pushlstring(new CStringSpan(str));
                }
            },
            { typeof(CStringRef), (lua.State l, ref byte addr) =>
                {
                    CStringRef str = Ref.ConvertRef<byte, CStringRef>(ref addr);
                    if (str.IsNull()) l.pushnil();
                    else l.pushlstring(str);
                }
            },
            { typeof(CString), (lua.State l, ref byte addr) =>
                {
                    CString str = Ref.ConvertRef<byte, CString>(ref addr);
                    if (str == null || str.IsNull()) l.pushnil();
                    else l.pushlstring(str);
                }
            },
            // TODO: LuaTable/Func Wrapper.
        };
        public static void PushLua<T>(this lua.State l, T value)
        {
            if (_PushPrimitiveDelegates.TryGetValue(typeof(T), out var pushDelegate))
            {
                pushDelegate(l, ref Ref.ConvertRef<T, byte>(ref value));
            }
            else
            {
                l.PushUserData(value);
            }
        }

        public static bool GetLua<T>(this lua.State l, int index, out T val)
        {
            if (l.type(index) == lua.TUSERDATA)
            {
                var attach = LuaGlobalAttachment.Get(l);
                if (attach.ObjectPool.TryGetPooled(l, index, out var id, out object cached))
                {
                    if (cached == null)
                    {
                        val = default;
                        return true;
                    }
                    else if (cached is T rv)
                    {
                        val = rv;
                        return true;
                    }
                    else
                    {
                        val = default;
                        return false;
                    }
                }
                else
                {
                    // Need not reg cache, the reg happens when PushObject, not when Get.
                    return l.GetUserData<T>(index, out val);
                }
            }
            else
            {
                return GetLuaPrimitive(l, index, out val);
            }
        }

        private static bool TryConvert<F, T>(F value, out T val)
        {
            if (typeof(T) == typeof(F))
            {
                val = Ref.ConvertRef<F, T>(ref value);
                return true;
            }
            else
            {
                if (typeof(T).IsAssignableFrom(typeof(F)))
                {
                    val = (T)(object)value;
                    return true;
                }
                else
                {
                    val = default;
                    return false;
                }
            }
        }
        internal static ref byte TryConvertPrimitiveValueType(ref byte src, int luatype, Type targetType, ref long ival, ref double nval, out decimal slot, out bool success)
        {
            switch (luatype)
            {
                case lua.TNUMBER:
                    {
                        if (Ref.RefEquals(ref src, ref Ref.ConvertRef<long, byte>(ref ival)))
                        {
                            success = TryConvertInteger(ival, out slot, targetType);
                            return ref Ref.ConvertRef<decimal, byte>(ref slot);
                        }
                        else if (Ref.RefEquals(ref src, ref Ref.ConvertRef<double, byte>(ref nval)))
                        {
                            success = TryConvertNumber(nval, out slot, targetType);
                            return ref Ref.ConvertRef<decimal, byte>(ref slot);
                        }
                        else
                        {
                            success = false;
                            slot = 0;
                            return ref Ref.GetEmptyRef<byte>();
                        }
                    }
                case lua.TBOOLEAN:
                case lua.TLIGHTUSERDATA:
                    {
                        success = TryConvertInteger(ival, out slot, targetType);
                        return ref Ref.ConvertRef<decimal, byte>(ref slot);
                    }
                default:
                    {
                        success = false;
                        slot = 0;
                        return ref Ref.GetEmptyRef<byte>();
                    }
            }
        }
        private delegate void ConvertIntegerDelegate(long ival, ref byte val);
        private static readonly Dictionary<Type, ConvertIntegerDelegate> _ConvertIntegerDelegates = new Dictionary<Type, ConvertIntegerDelegate>()
        {
            { typeof(byte), (long ival, ref byte val) => { val = (byte)ival; } },
            { typeof(sbyte), (long ival, ref byte val) => { Ref.ConvertRef<byte, sbyte>(ref val) = (sbyte)ival; } },
            { typeof(short), (long ival, ref byte val) => { Ref.ConvertRef<byte, short>(ref val) = (short)ival; } },
            { typeof(ushort), (long ival, ref byte val) => { Ref.ConvertRef<byte, ushort>(ref val) = (ushort)ival; } },
            { typeof(int), (long ival, ref byte val) => { Ref.ConvertRef<byte, int>(ref val) = (int)ival; } },
            { typeof(uint), (long ival, ref byte val) => { Ref.ConvertRef<byte, uint>(ref val) = (uint)ival; } },
            { typeof(long), (long ival, ref byte val) => { Ref.ConvertRef<byte, long>(ref val) = ival; } },
            { typeof(ulong), (long ival, ref byte val) => { Ref.ConvertRef<byte, ulong>(ref val) = (ulong)ival; } },

            { typeof(char), (long ival, ref byte val) => { Ref.ConvertRef<byte, char>(ref val) = (char)ival; } },
            { typeof(decimal), (long ival, ref byte val) => { Ref.ConvertRef<byte, decimal>(ref val) = (decimal)ival; } },

            { typeof(bool), (long ival, ref byte val) => { Ref.ConvertRef<byte, bool>(ref val) = ival != 0; } },

            { typeof(IntPtr), (long ival, ref byte val) => { Ref.ConvertRef<byte, IntPtr>(ref val) = (IntPtr)ival; } },
            { typeof(UIntPtr), (long ival, ref byte val) => { Ref.ConvertRef<byte, UIntPtr>(ref val) = (UIntPtr)ival; } },

            { typeof(float), (long ival, ref byte val) => { Ref.ConvertRef<byte, float>(ref val) = (float)ival; } },
            { typeof(double), (long ival, ref byte val) => { Ref.ConvertRef<byte, double>(ref val) = (double)ival; } },
        };
        private static bool TryConvertInteger<T>(long ival, out T val)
        {
            if (_ConvertIntegerDelegates.TryGetValue(typeof(T), out var del))
            {
                del(ival, ref Ref.ConvertRef<T, byte>(ref Ref.IgnoreOut(out val)));
                return true;
            }
            else if (typeof(T).IsEnum && _ConvertIntegerDelegates.TryGetValue(Enum.GetUnderlyingType(typeof(T)), out del))
            {
                del(ival, ref Ref.ConvertRef<T, byte>(ref Ref.IgnoreOut(out val)));
                return true;
            }
            else
            {
                val = default;
                return false;
            }
        }
        private static bool TryConvertInteger(long ival, out decimal slot, Type expectedType)
        {
            if (_ConvertIntegerDelegates.TryGetValue(expectedType, out var del))
            {
                del(ival, ref Ref.ConvertRef<decimal, byte>(ref Ref.IgnoreOut(out slot)));
                return true;
            }
            else if (expectedType.IsEnum && _ConvertIntegerDelegates.TryGetValue(Enum.GetUnderlyingType(expectedType), out del))
            {
                del(ival, ref Ref.ConvertRef<decimal, byte>(ref Ref.IgnoreOut(out slot)));
                return true;
            }
            else
            {
                slot = 0;
                return false;
            }
        }
        private delegate void ConvertNumberDelegate(double nval, ref byte val);
        private static readonly Dictionary<Type, ConvertNumberDelegate> _ConvertNumberDelegates = new Dictionary<Type, ConvertNumberDelegate>()
        {
            { typeof(byte), (double nval, ref byte val) => { val = (byte)nval; } },
            { typeof(sbyte), (double nval, ref byte val) => { Ref.ConvertRef<byte, sbyte>(ref val) = (sbyte)nval; } },
            { typeof(short), (double nval, ref byte val) => { Ref.ConvertRef<byte, short>(ref val) = (short)nval; } },
            { typeof(ushort), (double nval, ref byte val) => { Ref.ConvertRef<byte, ushort>(ref val) = (ushort)nval; } },
            { typeof(int), (double nval, ref byte val) => { Ref.ConvertRef<byte, int>(ref val) = (int)nval; } },
            { typeof(uint), (double nval, ref byte val) => { Ref.ConvertRef<byte, uint>(ref val) = (uint)nval; } },
            { typeof(long), (double nval, ref byte val) => { Ref.ConvertRef<byte, long>(ref val) = (long)nval; } },
            { typeof(ulong), (double nval, ref byte val) => { Ref.ConvertRef<byte, ulong>(ref val) = (ulong)nval; } },

            { typeof(char), (double nval, ref byte val) => { Ref.ConvertRef<byte, char>(ref val) = (char)nval; } },
            { typeof(decimal), (double nval, ref byte val) => { Ref.ConvertRef<byte, decimal>(ref val) = (decimal)nval; } },

            { typeof(bool), (double nval, ref byte val) => { Ref.ConvertRef<byte, bool>(ref val) = nval != 0; } },

            { typeof(IntPtr), (double nval, ref byte val) => { Ref.ConvertRef<byte, IntPtr>(ref val) = (IntPtr)(long)nval; } },
            { typeof(UIntPtr), (double nval, ref byte val) => { Ref.ConvertRef<byte, UIntPtr>(ref val) = (UIntPtr)(long)nval; } },

            { typeof(float), (double nval, ref byte val) => { Ref.ConvertRef<byte, float>(ref val) = (float)nval; } },
            { typeof(double), (double nval, ref byte val) => { Ref.ConvertRef<byte, double>(ref val) = nval; } },
        };
        private static bool TryConvertNumber<T>(double nval, out T val)
        {
            if (_ConvertNumberDelegates.TryGetValue(typeof(T), out var del))
            {
                del(nval, ref Ref.ConvertRef<T, byte>(ref Ref.IgnoreOut(out val)));
                return true;
            }
            else if (typeof(T).IsEnum && _ConvertNumberDelegates.TryGetValue(Enum.GetUnderlyingType(typeof(T)), out del))
            {
                del(nval, ref Ref.ConvertRef<T, byte>(ref Ref.IgnoreOut(out val)));
                return true;
            }
            else
            {
                val = default;
                return false;
            }
        }
        private static bool TryConvertNumber(double nval, out decimal slot, Type expectedType)
        {
            if (_ConvertNumberDelegates.TryGetValue(expectedType, out var del))
            {
                del(nval, ref Ref.ConvertRef<decimal, byte>(ref Ref.IgnoreOut(out slot)));
                return true;
            }
            else if (expectedType.IsEnum && _ConvertNumberDelegates.TryGetValue(Enum.GetUnderlyingType(expectedType), out del))
            {
                del(nval, ref Ref.ConvertRef<decimal, byte>(ref Ref.IgnoreOut(out slot)));
                return true;
            }
            else
            {
                slot = 0;
                return false;
            }
        }
        public static bool GetLuaPrimitive<T>(this lua.State l, int index, out T val)
        {
            int type = l.type(index);
            switch (type)
            {
                case lua.TNUMBER:
                    {
                        if (l.isinteger(index))
                        {
                            long i = l.tointeger(index);
                            if (!typeof(T).IsValueType)
                            {
                                return TryConvert<long, T>(i, out val);
                            }
                            else
                            {
                                return TryConvertInteger<T>(i, out val);
                            }
                        }
                        else
                        {
                            double n = l.tonumber(index);
                            if (!typeof(T).IsValueType)
                            {
                                return TryConvert<double, T>(n, out val);
                            }
                            else
                            {
                                return TryConvertNumber<T>(n, out val);
                            }
                        }
                    }
                case lua.TSTRING:
                    {
                        if (typeof(T) == typeof(CStringRef))
                        {
                            CStringRef str = l.tolstring(index);
                            val = Ref.ConvertRef<CStringRef, T>(ref str);
                            return true;
                        }
                        else if (typeof(T) == typeof(CString))
                        {
                            CString str = l.tolstring(index);
                            val = Ref.ConvertRef<CString, T>(ref str);
                            return true;
                        }
                        else
                        {
                            var str = l.tolstring(index).ToString();
                            if (str is T tval)
                            {
                                val = tval;
                                return true;
                            }
                            else
                            {
                                val = default;
                                return false;
                            }
                        }
                    }
                case lua.TBOOLEAN:
                    {
                        bool b = l.toboolean(index);
                        if (!typeof(T).IsValueType)
                        {
                            return TryConvert<long, T>(b ? 1 : 0, out val);
                        }
                        else
                        {
                            return TryConvertInteger<T>(b ? 1 : 0, out val);
                        }
                    }
                case lua.TLIGHTUSERDATA:
                    {
                        IntPtr p = l.touserdata(index);
                        if (!typeof(T).IsValueType)
                        {
                            return TryConvert<long, T>((long)p, out val);
                        }
                        else
                        {
                            return TryConvertInteger<T>((long)p, out val);
                        }
                    }
                // TODO: LuaTable/Func Wrapper.
                case lua.TNONE:
                case lua.TNIL:
                    {
                        if (!typeof(T).IsValueType)
                        {
                            val = default;
                            return true;

                        }
                        else
                        {
                            val = default;
                            return false;
                        }
                    }
                default:
                    {
                        val = default;
                        return false;
                    }
            }
        }
        public static T GetLua<T>(this lua.State l, int index)
        {
            l.GetLua(index, out T val);
            return val;
        }
        public static ref byte GetAddress(this lua.State l, int index, out int luatype, out object objval, out bool isobj, out long ival, out double nval)
        {
            if ((luatype = l.type(index)) == lua.TUSERDATA)
            {
                ival = default;
                nval = default;
                ref byte udaddr = ref l.GetUserDataAddress(index, out objval, out isobj, out int datasize);
                return ref Ref.Unprotect(in udaddr);
            }
            else
            {
                ref byte baddr = ref GetLuaPrimitiveAddress(l, index, out objval, out ival, out nval);
                isobj = Ref.RefEquals(ref baddr, ref Ref.ConvertRef<object, byte>(ref objval));
                return ref baddr;
            }
        }
        public static ref byte GetLuaPrimitiveAddress(this lua.State l, int index, out object objval, out long ival, out double nval)
        {
            int type = l.type(index);
            switch (type)
            {
                case lua.TNUMBER:
                    {
                        if (l.isinteger(index))
                        {
                            long val = l.tointeger(index);
                            objval = null;
                            ival = val;
                            nval = 0;
                            return ref Ref.ConvertRef<long, byte>(ref ival);
                        }
                        else
                        {
                            double n = l.tonumber(index);
                            objval = null;
                            ival = 0;
                            nval = n;
                            return ref Ref.ConvertRef<double, byte>(ref nval);
                        }
                    }
                case lua.TSTRING:
                    {
                        var str = l.tolstring(index).ToString();
                        ival = 0;
                        nval = 0;
                        objval = str.ToString();
                        return ref Ref.ConvertRef<object, byte>(ref objval);
                    }
                case lua.TBOOLEAN:
                    {
                        bool b = l.toboolean(index);
                        ival = b ? 1L : 0L;
                        nval = 0;
                        objval = null;
                        return ref Ref.ConvertRef<long, byte>(ref ival);
                    }
                case lua.TLIGHTUSERDATA:
                    {
                        var p = l.touserdata(index);
                        ival = p.ToInt64();
                        nval = 0;
                        objval = null;
                        return ref Ref.ConvertRef<long, byte>(ref ival);
                    }
                    // TODO: LuaTable/Func Wrapper.
                default:
                    {
                        objval = null;
                        ival = 0;
                        nval = 0;
                        return ref Ref.GetEmptyRef<byte>();
                    }
            }
        }
        public static ref T GetRef<T>(this lua.State l, int index, out T val)
        {
            ref byte addr = ref l.GetAddress(index, out _, out object objval, out bool isobj, out long ival, out double nval);
            if (isobj)
            {
                if (objval is T oval)
                {
                    val = oval;
                    if (typeof(T).IsValueType)
                    {
                        return ref objval.Unbox<T>();
                    }
                    else
                    {
                        return ref Ref.ConvertRef<byte, T>(ref addr);
                    }
                }
                else
                {
                    val = default;
                    if (!typeof(T).IsValueType)
                    {
                        return ref Ref.ConvertRef<byte, T>(ref addr);
                    }
                    else
                    {
                        return ref val;
                    }
                }
            }
            else
            {
                if (Ref.RefEquals(ref addr, ref Ref.ConvertRef<long, byte>(ref ival)))
                { // use out slot. this means lua primitive types.
                    TryConvertInteger<T>(ival, out val);
                    return ref val;
                }
                else if (Ref.RefEquals(ref addr, ref Ref.ConvertRef<double, byte>(ref nval)))
                {
                    TryConvertNumber<T>(nval, out val);
                    return ref val;
                }
                else
                {
                    ref T rv = ref Ref.ConvertRef<byte, T>(ref addr);
                    val = rv;
                    return ref rv;
                }
            }
        }
    }
}
