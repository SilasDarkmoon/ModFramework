using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using lua = Mod.Lua.LuaLib;

namespace Mod.Lua
{
    internal static partial class LuaExporter
    {
        public static readonly lua.CFunction LuaFuncAutoDisposeGC = new lua.CFunction(LuaMetaAutoDisposeGC);
        [AOT.MonoPInvokeCallback(typeof(lua.CFunction))]
        public static int LuaMetaAutoDisposeGC(lua.State l)
        {
            var lobj = l.GetUserData(1);
            var target = lobj.GetTargetAndDispose<IDisposable>();
            try
            {
                target?.Dispose();
            }
            catch (Exception e)
            {
                // TODO: log error
            }
            return 0;
        }

        public static readonly lua.CFunction LuaFuncCachedGC = new lua.CFunction(LuaMetaCachedGC);
        [AOT.MonoPInvokeCallback(typeof(lua.CFunction))]
        public static int LuaMetaCachedGC(lua.State l)
        {
            var lobj = l.GetUserData(1);
            var id = l.topointer(1);
            var target = lobj.GetTargetAndDispose<object>();
            LuaGlobalAttachment.Get(l).ObjectPool.Unreg(id, target);
            return 0;
        }

        public static readonly lua.CFunction LuaFuncRefGC = new lua.CFunction(LuaMetaRefGC);
        [AOT.MonoPInvokeCallback(typeof(lua.CFunction))]
        public static int LuaMetaRefGC(lua.State l)
        {
            var lobj = l.GetUserDataUnionRef(1);
            lobj.R.Dispose();
            return 0;
        }

        public static readonly lua.CFunction LuaFuncCommonIndex = new lua.CFunction(LuaMetaCommonIndex);
        [AOT.MonoPInvokeCallback(typeof(lua.CFunction))]
        public static int LuaMetaCommonIndex(lua.State l)
        {
            l.getuservalue(1);
            var extype = l.type(-1);
            if (extype == lua.TTABLE || extype == lua.TUSERDATA)
            {
                l.pushvalue(2);
                l.gettable(-2);
                if (!l.isnoneornil(-1))
                { // extra fields
                    return 1;
                }
            }

            var handler = l.GetUserDataTypeHandler(1);
            if (handler == null)
            {
                return 0;
            }
            int up1 = lua.upvalueindex(1);
            var keytype = l.type(2);
            if (keytype != lua.TSTRING)
            {
                // non-string keys should not be cached in member table!
                // Should only check indexer for non-string keys.
                // If you need a string for indexer, wrap it to a userdata first!
                l.pushlightuserdata(new IntPtr(SubMetaId_Indexer));
                l.rawget(up1);
                if (l.islightuserdata(-1))
                {
                    int submetaindex = (int)l.touserdata(-1);
                    if (submetaindex < 0)
                    { // no indexer.
                        return 0;
                    }
                    else
                    { // Try call indexer (this[key]).
                        return LogCallIndexResult(handler.CallIndex(l, submetaindex));
                    }
                }
                else if (l.isnoneornil(-1))
                { // search for indexer
                    var submetaindex = SearchMemberAndCache(l, handler, "[]");
                    if (submetaindex >= 0)
                    {
                        return LogCallIndexResult(handler.CallIndex(l, submetaindex));
                    }
                    else
                    { // -1: not found; -2: should not happen
                        return 0;
                    }
                }
                else
                {
                    return 0;
                }
            }

            l.pushvalue(2);
            l.rawget(up1);
            if (l.islightuserdata(-1))
            {
                int submetaindex = (int)l.touserdata(-1);
                if (submetaindex < 0)
                { // no such field.
                    return 0;
                }
                else
                { // redirected to TypeHandler.
                    return LogCallIndexResult(handler.CallIndex(l, submetaindex));
                }
            }
            else if (l.isnoneornil(-1))
            {
                string key = l.tolstring(2);
                int submetaindex = SearchMemberAndCache(l, handler, key);
                if (submetaindex >= 0)
                { // found.
                    return LogCallIndexResult(handler.CallIndex(l, submetaindex));
                }
                else if (submetaindex == SubMetaId_NoSuchField)
                { // not found.
                    return 0;
                }
                else
                { // -2 etc. indicating it's a const value already pushed to lua stack
                    return 1;
                }
            }
            else
            { // const members. (Methods and etc...)
                return 1;
            }
        }
        private static int SearchMemberAndCache(lua.State l, ILuaTypeHandler handler, string key)
        {
            int up1 = lua.upvalueindex(1);
            l.pushlightuserdata(lua.Consts._UKEY_META_IS_COMPLETE);
            l.rawget(up1);
            bool isFullMetaBuilt = l.toboolean(-1);
            l.pop(1);
            if (isFullMetaBuilt)
            {
                return SubMetaId_NoSuchField;
            }

            handler = handler ?? l.GetUserDataTypeHandler(1);
            int submetaindex = handler.SearchMember(key);
            if (handler.IsMetaComplete)
            {
                if (l.getmetatable(1))
                {
                    handler.FillMetaTableAndCompleteFlag(l);
                    l.pop(1);
                }
            }
            else
            {
                if (key == "[]")
                {
                    l.pushlightuserdata(new IntPtr(SubMetaId_Indexer));
                }
                else
                {
                    l.pushvalue(2);
                }
                if (submetaindex >= 0)
                { // found.
                    l.pushlightuserdata(new IntPtr(submetaindex));
                    l.rawset(up1);
                }
                else if (submetaindex == SubMetaId_NoSuchField)
                { // not found.
                    l.pushlightuserdata(new IntPtr(-1));
                    l.rawset(up1);
                }
                else
                { // -2 etc. indicating it's a const value already pushed to lua stack
                    l.pushvalue(-2);
                    l.rawset(up1);
                }
            }
            return submetaindex;
        }
        private static int LogCallIndexResult(int code)
        {
            if (code <= 0)
            {
                // TODO: log error (unable to get key:XXX)
                return SubMetaId_IndexerFail;
            }
            else
            {
                return SubMetaId_IndexerSuccess;
            }
        }

        public static readonly lua.CFunction LuaFuncCommonNewIndex = new lua.CFunction(LuaMetaCommonNewIndex);
        [AOT.MonoPInvokeCallback(typeof(lua.CFunction))]
        public static int LuaMetaCommonNewIndex(lua.State l)
        {
            bool hasExtFields = true;
            using (l.Scope())
            {
                l.getuservalue(1);
                var extype = l.type(-1);
                hasExtFields = extype == lua.TTABLE || extype == lua.TUSERDATA;
                if (hasExtFields)
                {
                    l.pushvalue(2);
                    l.rawget(-2);
                    if (!l.isnoneornil(-1))
                    { // extra fields
                        l.pushvalue(2);
                        l.pushvalue(3);
                        l.settable(-4);
                        return 0;
                    }
                }
                else
                {
                    hasExtFields = extype == lua.TNONE || extype == lua.TNIL;
                }
            }

            var handler = l.GetUserDataTypeHandler(1);
            if (handler == null)
            {
                if (hasExtFields) SetExFields(l);
                return 0;
            }
            int up1 = lua.upvalueindex(1);
            var keytype = l.type(2);
            if (keytype != lua.TSTRING)
            {
                // non-string keys should not be cached in member table!
                // Should only check indexer for non-string keys.
                // If you need a string for indexer, wrap it to a userdata first!
                l.pushlightuserdata(new IntPtr(SubMetaId_Indexer));
                l.rawget(up1);
                if (l.islightuserdata(-1))
                {
                    int submetaindex = (int)l.touserdata(-1);
                    if (submetaindex < 0)
                    { // no indexer.
                        if (hasExtFields) SetExFields(l);
                        return 0;
                    }
                    else
                    { // Try call indexer (this[key]).
                        if (LogCallNewIndexResult(handler.CallNewIndex(l, submetaindex)) == SubMetaId_NoSuchField)
                        {
                            if (hasExtFields) SetExFields(l);
                        }
                        return 0;
                    }
                }
                else if (l.isnoneornil(-1))
                { // search for indexer
                    var submetaindex = SearchMemberAndCache(l, handler, "[]");
                    if (submetaindex >= 0)
                    {
                        if (LogCallNewIndexResult(handler.CallNewIndex(l, submetaindex)) == SubMetaId_NoSuchField)
                        {
                            if (hasExtFields) SetExFields(l);
                        }
                        return 0;
                    }
                    else if (submetaindex == SubMetaId_NoSuchField)
                    { // -1: not found;
                        if (hasExtFields) SetExFields(l);
                        return 0;
                    }
                    else
                    { // -2: const: should not happen
                        return 0;
                    }
                }
                else
                { // const: should not happen
                    return 0;
                }
            }

            l.pushvalue(2);
            l.rawget(up1);
            if (l.islightuserdata(-1))
            {
                int submetaindex = (int)l.touserdata(-1);
                if (submetaindex < 0)
                { // no such field.
                    if (hasExtFields) SetExFields(l);
                    return 0;
                }
                else
                { // redirected to TypeHandler.
                    if (LogCallNewIndexResult(handler.CallNewIndex(l, submetaindex)) == SubMetaId_NoSuchField)
                    {
                        if (hasExtFields) SetExFields(l);
                    }
                    return 0;
                }
            }
            else if (l.isnoneornil(-1))
            {
                string key = l.tolstring(2);
                int submetaindex = SearchMemberAndCache(l, handler, key);
                if (submetaindex >= 0)
                { // found.
                    if (LogCallNewIndexResult(handler.CallNewIndex(l, submetaindex)) == SubMetaId_NoSuchField)
                    {
                        if (hasExtFields) SetExFields(l);
                    }
                    return 0;
                }
                else if (submetaindex == SubMetaId_NoSuchField)
                { // not found.
                    if (hasExtFields) SetExFields(l);
                    return 0;
                }
                else
                { // -2 etc. indicating it's a const value already push to lua stack
                    return 0;
                }
            }
            else
            { // const members. (Methods and etc...)
                return 0;
            }
        }
        private static void SetExFields(lua.State l)
        {
            l.getuservalue(1);
            if (l.isnoneornil(-1))
            {
                l.pop(1);
                l.newtable();
                l.pushvalue(-1);
                l.setuservalue(1);
            }
            l.pushvalue(2);
            l.pushvalue(3);
            l.settable(-3);
            l.pop(1);
        }
        private static int LogCallNewIndexResult(int code)
        {
            if (code == SubMetaId_NoSuchField)
            { // no such field. - need not log.
                return SubMetaId_NoSuchField;
            }
            else if (code <= 0)
            {
                // TODO: log error (unable to set key:XXX)
                return SubMetaId_IndexerFail;
            }
            else
            {
                return SubMetaId_IndexerSuccess;
            }
        }

        public static void FillCommonMeta(lua.State l)
        {
            l.newtable(); // field cache.

            l.pushlightuserdata(lua.Consts._UKEY_MEMBER_CACHE);
            l.pushvalue(-2);
            l.rawset(-4);

            l.pushlstring(lua.Consts.SKEY_INDEX.CString);
            l.pushvalue(-2);
            l.pushcclosure(LuaFuncCommonIndex, 1);
            l.rawset(-4);

            l.pushlstring(lua.Consts.SKEY_NEWINDEX.CString);
            l.pushvalue(-2);
            l.pushcclosure(LuaFuncCommonNewIndex, 1);
            l.rawset(-4);

            l.pop(1);
        }
    }
}
