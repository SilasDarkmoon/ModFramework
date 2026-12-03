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
        internal static ref LuaUserDataHeader GetUserDataHeader(this lua.State l, int index)
        {
            IntPtr addr = l.touserdata(index);
            return ref RawRef.Of(addr).GetRef<LuaUserDataHeader>();
        }

        internal static LuaUserData GetUserData(this lua.State l, int index)
        {
            ref var header = ref GetUserDataHeader(l, index);
            if ((header.Flags & LuaUserDataFlags.UserDataKind) == LuaUserDataFlags.Object)
            {
                return RawRef.Of(ref header).GetValue<LuaUserData>();
            }
            else
            {
                return default;
            }
        }
        internal static LuaUserDataUnionRef GetUserDataUnionRef(this lua.State l, int index)
        {
            ref var header = ref GetUserDataHeader(l, index);
            if ((header.Flags & LuaUserDataFlags.UserDataKind) == LuaUserDataFlags.UnionRef)
            {
                return RawRef.Of(ref header).GetValue<LuaUserDataUnionRef>();
            }
            else
            {
                return default;
            }
        }

        internal static ref T ConvertLuaUserData<T>(this ref LuaUserDataHeader header)
        {
            return ref UnsafeEx.ConvertRef<LuaUserDataHeader, T>(ref header);
        }

        public static ref byte GetUserDataAddress(this lua.State l, int index, out object objval, out bool isobj, out int dataSize)
        {
            ref var header = ref GetUserDataHeader(l, index);
            switch (header.Flags & LuaUserDataFlags.UserDataKind)
            {
                case LuaUserDataFlags.Object:
                    {
                        var lobj = header.ConvertLuaUserData<LuaUserData>();
                        var rv = lobj.TargetObject;
                        objval = rv;
                        isobj = true;
                        dataSize = IntPtr.Size;
                        return ref Ref.ConvertRef<object, byte>(ref objval);
                    }
                case LuaUserDataFlags.ValueType:
                    {
                        ref var rlobj = ref ConvertLuaUserData<LuaUserDataValueType<byte>>(ref header);
                        objval = null;
                        isobj = false;
                        dataSize = header.UserDataSize - LuaUserDataHeader.Size;
                        return ref rlobj.Data;
                    }
                case LuaUserDataFlags.UnionRef:
                    {
                        if (LuaUserDataUnionRef.Size == header.UserDataSize)
                        {
                            var ud = header.ConvertLuaUserData<LuaUserDataUnionRef>();
                            if (header.TypeHandler is ILuaTypeHandler handler && handler.T is Type refType && !refType.IsValueType)
                            {
                                objval = ud.R.GetValue<object>();
                                isobj = true;
                                dataSize = -1;
                                return ref ud.R.GetRef<byte>();
                            }
                            else
                            {
                                objval = null;
                                isobj = false;
                                dataSize = -1;
                                return ref ud.R.GetRef<byte>();
                            }
                        }
                        else
                        {
                            objval = null;
                            isobj = false;
                            dataSize = 0;
                            return ref Ref.GetEmptyRef<byte>();
                        }
                    }
                case LuaUserDataFlags.Adapter:
                    {
                        l.getiuservalue(index, 2);
                        ref byte rv = ref GetUserDataAddress(l, -1, out objval, out isobj, out dataSize);
                        if (header.TypeHandler is ILuaTypeAdapter adapter && header.UserDataSize > LuaUserDataHeader.Size)
                        {
                            ref byte resolved = ref adapter.Resolve(ref rv, ref objval, ref isobj, ref dataSize, in header.GetDataAddress());
                            rv = ref resolved;
                        }
                        l.pop(1);
                        return ref rv;
                    }
                default:
                    {
                        objval = null;
                        isobj = false;
                        dataSize = 0;
                        return ref Ref.GetEmptyRef<byte>();
                    }
            }
        }
        public static ref T GetUserDataRef<T>(this lua.State l, int index, out T value, out object objval)
        {
            ref byte addr = ref GetUserDataAddress(l, index, out objval, out bool isObj, out int dataSize);
            if (Ref.IsEmpty(ref addr))
            {
                value = default;
                return ref Ref.GetEmptyRef<T>();
            }
            bool tIsValueType = typeof(T).IsValueType;
            if (!tIsValueType)
            { // get an object.
                if (isObj)
                { // from a object.
                    if (objval == null)
                    { // ref to a null object.
                        value = default;
                        return ref Ref.ConvertRef<byte, T>(ref addr);
                    }
                    if (objval is T tobj)
                    {
                        value = tobj;
                        return ref Ref.ConvertRef<byte, T>(ref addr);
                    }
                    else
                    { // object type mismatch!
                        value = default;
                        return ref Ref.GetEmptyRef<T>();
                    }
                }
                else
                {
                    ref var header = ref GetUserDataHeader(l, index);
                    if (header.TypeHandler is ILuaTypeHandler handler && handler.T != null)
                    {
                        if (handler.T.IsValueType)
                        { // from a ValueType
                            var obj = UnsafeEx.GetUninitializedObject(handler.T);
                            if (obj is T rv)
                            {
                                var valueTypeSize = UnsafeEx.Size(handler.T);
                                if (dataSize < 0 || dataSize >= valueTypeSize)
                                {
                                    UnsafeEx.MemCopy(ref obj.GetHeadRef(), 0, ref addr, 0, valueTypeSize);
                                    value = rv;
                                    return ref value;
                                }
                            }
                            { // what the hell? type mismatch!
                                value = default;
                                return ref Ref.GetEmptyRef<T>();
                            }
                        }
                        else
                        {
                            value = default;
                            return ref Ref.GetEmptyRef<T>();
                        }
                    }
                    // no handler or typeless handler, go to unsafe path (typeless UnionRef?) too.
                }
            }
            else
            { // get a ValueType
                if (isObj)
                { // from an obj
                    if (objval is T tobj)
                    {
                        value = tobj;
                        return ref objval.Unbox<T>();
                    }
                    else
                    { // object type mismatch!
                        value = default;
                        return ref Ref.GetEmptyRef<T>();
                    }
                }
                else
                {
                    ref var header = ref GetUserDataHeader(l, index);
                    if (header.TypeHandler is ILuaTypeHandler handler && handler.T != null)
                    {
                        if ((dataSize < 0 || dataSize >= UnsafeEx.RawSize<T>()) && handler.T == typeof(T))
                        { // from a ValueType
                            ref T rrv = ref Ref.ConvertRef<byte, T>(ref addr);
                            value = rrv;
                            return ref rrv;
                        }
                        else
                        { // type mismatch!
                            value = default;
                            return ref Ref.GetEmptyRef<T>();
                        }
                    }
                    // no handler or typeless handler, go to unsafe path (typeless UnionRef?)
                }
            }

            if (dataSize < 0 || dataSize >= UnsafeEx.RawSize<T>())
            { // get an object from a UnionRef<object> OR get a ValueType
                ref T rrv = ref Ref.ConvertRef<byte, T>(ref addr);
                value = rrv;
                return ref rrv;
            }
            else
            { // what the hell? type mismatch!
                value = default;
                return ref Ref.GetEmptyRef<T>();
            }
        }
        public static ref T GetUserDataRef<T>(this lua.State l, int index, out T value)
        {
            return ref Ref.Unprotect(in GetUserDataRef<T>(l, index, out value, out _));
        }
        public static bool GetUserData<T>(this lua.State l, int index, out T value)
        {
            return !Ref.IsEmpty(ref GetUserDataRef<T>(l, index, out value));
        }
        public static T GetUserData<T>(this lua.State l, int index)
        {
            GetUserDataRef<T>(l, index, out T rv);
            return rv;
        }

        public static ILuaTypeHandler GetUserDataTypeHandler(this lua.State l, int index)
        {
            var header = GetUserDataHeader(l, index);
            return header.TypeHandler;
        }
        public static Type GetUserDataType(this lua.State l, int index)
        {
            return GetUserDataTypeHandler(l, index)?.T;
        }

        public static void PushAdapterParent(this lua.State l, int index, ref byte resultEx)
        {
            bool isFirstIter = true;
            Type extype = null;
            for (; ; )
            {
                if (isFirstIter)
                {
                    l.pushvalue(index);
                    isFirstIter = false;
                }
                else
                {
                    l.getiuservalue(-1, 2);
                    l.remove(-2);
                }
                if (!l.isuserdata(-1))
                { // not an userdata? adapted to primitive types.
                    break;
                }
                ref var header = ref GetUserDataHeader(l, -1);
                if ((header.Flags & LuaUserDataFlags.UserDataKind) != LuaUserDataFlags.Adapter)
                { // not an adapter? done.
                    break;
                }
                if (header.UserDataSize <= LuaUserDataHeader.Size)
                { // slim adapter.
                    continue;
                }
                var adapter = header.TypeHandler as ILuaTypeAdapter;
                if (adapter == null || adapter.AdapterExType == null)
                { // slim adapter.
                    continue;
                }
                if (extype == null)
                {
                    extype = adapter.AdapterExType;
                }
                if (!adapter.CalculateEx(extype, ref resultEx, in header.GetDataAddress()))
                {
                    break;
                }
            }
        }
        public static void UnwrapAdapter(this lua.State l, int index)
        {
            throw new NotImplementedException();
        }

        internal static void FillMetaTableAndCompleteFlag(this ILuaTypeHandler handler, lua.State l)
        {
            handler.FillMetaTable(l);
            if (handler.IsMetaComplete)
            {
                using (l.Scope())
                {
                    l.pushlightuserdata(lua.Consts._UKEY_MEMBER_CACHE);
                    l.rawget(-2);
                    l.pushlightuserdata(lua.Consts._UKEY_META_IS_COMPLETE);
                    l.pushboolean(true);
                    l.rawset(-3);
                }
            }
        }
        public static void PushUserData(this lua.State l, object obj, ILuaTypeHandler typehandler)
        {
            var lobj = new LuaUserData(obj, typehandler.R);
            var udaddr = l.newuserdata(LuaUserData.Size);
            RawRef.Of(udaddr).GetRef<LuaUserData>() = lobj;
            bool newmeta = true;
            if (typehandler.MetaName is PCString metaname)
            {
                newmeta = l.newmetatable(metaname.CString);
            }
            else
            {
                l.newtable();
            }
            if (newmeta)
            {
                l.pushlstringn(lua.Consts.SKEY_GC.CString);
                l.pushcfunction(LuaExporter.LuaFuncCachedGC);
                l.rawset(-3);
                LuaExporter.FillCommonMeta(l);
                typehandler.FillMetaTableAndCompleteFlag(l);
            }
            l.setmetatable(-2);
        }
        internal static void PushBlittable<T>(this lua.State l, T val, ILuaTypeHandler typehandler)
        {
            var lobj = new LuaUserDataValueType<T>(val, typehandler.R);
            var udaddr = l.newuserdata(lobj.Header.UserDataSize);
            RawRef.Of(udaddr).GetRef<LuaUserDataValueType<T>>() = lobj;
            bool newmeta = true;
            if (typehandler.MetaName is PCString metaname)
            {
                newmeta = l.newmetatable(metaname.CString);
            }
            else
            {
                l.newtable();
            }
            if (newmeta)
            {
                LuaExporter.FillCommonMeta(l);
                typehandler.FillMetaTableAndCompleteFlag(l);
            }
            l.setmetatable(-2);
        }
        public static void PushUserData<T>(this lua.State l, T val, ILuaTypeHandler typehandler)
        {
            var blittable = typehandler.IsBlittable ?? UnsafeEx.IsBlittable<T>();
            if (!blittable)
            {
                PushUserData(l, (object)val, typehandler);
            }
            else
            {
                PushBlittable(l, val, typehandler);
            }
        }
        public static void PushAdapter(this lua.State l, int targetindex, ILuaTypeAdapter adapter)
        {
            var realtargetindex = l.absindex(targetindex);
            var lobj = new LuaUserDataAdapter(adapter.R);
            var udaddr = l.newuserdatauv(LuaUserDataHeader.Size, 2);
            RawRef.Of(udaddr).GetRef<LuaUserDataAdapter>() = lobj;
            l.pushvalue(realtargetindex);
            l.setiuservalue(-2, 2);
            if (adapter.ShouldInheritExtraFields)
            {
                l.getuservalue(realtargetindex);
                l.setuservalue(-2);
            }
            bool newmeta = true;
            if (adapter.MetaName is PCString metaname)
            {
                newmeta = l.newmetatable(metaname.CString);
            }
            else
            {
                l.newtable();
            }
            if (newmeta)
            {
                LuaExporter.FillCommonMeta(l);
                adapter.FillMetaTableAndCompleteFlag(l);
            }
            l.setmetatable(-2);
        }
        public static void PushAdapter<EX>(this lua.State l, int targetindex, ILuaTypeAdapter adapter, EX extra) where EX : unmanaged
        {
            var realtargetindex = l.absindex(targetindex);
            var lobj = new LuaUserDataAdapter<EX>(adapter.R, extra);
            var udaddr = l.newuserdatauv(lobj.Header.UserDataSize, 2);
            RawRef.Of(udaddr).GetRef<LuaUserDataAdapter<EX>>() = lobj;
            l.pushvalue(realtargetindex);
            l.setiuservalue(-2, 2);
            if (adapter.ShouldInheritExtraFields)
            {
                l.getuservalue(realtargetindex);
                l.setuservalue(-2);
            }
            bool newmeta = true;
            if (adapter.MetaName is PCString metaname)
            {
                newmeta = l.newmetatable(metaname.CString);
            }
            else
            {
                l.newtable();
            }
            if (newmeta)
            {
                LuaExporter.FillCommonMeta(l);
                adapter.FillMetaTableAndCompleteFlag(l);
            }
            l.setmetatable(-2);
        }
        public static void PushRef(this lua.State l, UnionRef r, ILuaTypeHandler refhandler)
        {
            var lobj = new LuaUserDataUnionRef(r, refhandler.R);
            var udaddr = l.newuserdata(lobj.Header.UserDataSize);
            RawRef.Of(udaddr).GetRef<LuaUserDataUnionRef>() = lobj;
            bool newmeta = true;
            if (refhandler.MetaName is PCString metaname)
            {
                newmeta = l.newmetatable(metaname.CString);
            }
            else
            {
                l.newtable();
            }
            if (newmeta)
            {
                l.pushlstringn(lua.Consts.SKEY_GC.CString);
                l.pushcfunction(LuaExporter.LuaFuncRefGC);
                l.rawset(-3);
                LuaExporter.FillCommonMeta(l);
                refhandler.FillMetaTableAndCompleteFlag(l);
            }
            l.setmetatable(-2);
        }
        public static void PushRef<T>(this lua.State l, UnionRef<T> r, ILuaTypeHandler refhandler)
        {
            var lobj = new LuaUserDataUnionRef<T>(r, refhandler.R);
            var udaddr = l.newuserdata(lobj.Header.UserDataSize);
            RawRef.Of(udaddr).GetRef<LuaUserDataUnionRef<T>>() = lobj;
            bool newmeta = true;
            if (refhandler.MetaName is PCString metaname)
            {
                newmeta = l.newmetatable(metaname.CString);
            }
            else
            {
                l.newtable();
            }
            if (newmeta)
            {
                l.pushlstringn(lua.Consts.SKEY_GC.CString);
                l.pushcfunction(LuaExporter.LuaFuncRefGC);
                l.rawset(-3);
                LuaExporter.FillCommonMeta(l);
                refhandler.FillMetaTableAndCompleteFlag(l);
            }
            l.setmetatable(-2);
        }
    }
}
