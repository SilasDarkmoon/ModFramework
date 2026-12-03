using System;
using Mod;
using Mod.LowLevel;
using Mod.Lua;
using Xunit;
using lua = Mod.Lua.LuaLib;

namespace Mod.Lua.Tests
{
    public class LuaExporterAccessorTests
    {
        private static lua.State NewState()
        {
            var L = lua.newstate();
            L.openselectedlibs(-1, 0);
            return L;
        }

        private static void AssertRoundTrip<T>(lua.State L, T value)
        {
            L.PushLua(value);
            T got = L.GetLua<T>(-1);
            Assert.Equal(value, got);
            L.pop(1);
        }

        [Fact]
        public void PushLua_GetLua_Primitives_RoundTrip()
        {
            var L = NewState();

            AssertRoundTrip(L, 123);
            AssertRoundTrip(L, 1234567890123L);
            AssertRoundTrip(L, 3.5f);
            AssertRoundTrip(L, 6.25);
            AssertRoundTrip(L, true);
            AssertRoundTrip(L, "hello");

            lua.close(L);
        }

        [Fact]
        public void GetLua_OutOverload_ReturnsSuccessFlag()
        {
            var L = NewState();

            L.pushinteger(42);
            Assert.True(L.GetLua<int>(-1, out int i));
            Assert.Equal(42, i);
            Assert.False(L.GetLua<string>(-1, out string s));
            Assert.Null(s);
            L.pop(1);

            L.pushlstringn(new CStringSpan("abc"));
            Assert.True(L.GetLua<string>(-1, out string str));
            Assert.Equal("abc", str);
            Assert.False(L.GetLua<int>(-1, out int notInt));
            Assert.Equal(0, notInt);
            L.pop(1);

            lua.close(L);
        }

        [Fact]
        public void GetLuaPrimitive_ConvertsNumbers()
        {
            var L = NewState();

            L.pushinteger(42);
            Assert.Equal(42, L.GetLua<int>(-1));
            Assert.Equal(42L, L.GetLua<long>(-1));
            Assert.Equal(42f, L.GetLua<float>(-1));
            Assert.Equal(42.0, L.GetLua<double>(-1));
            L.pop(1);

            L.pushnumber(2.5);
            Assert.Equal(2.5f, L.GetLua<float>(-1));
            Assert.Equal(2.5, L.GetLua<double>(-1));
            L.pop(1);

            lua.close(L);
        }

        [Fact]
        public void GetLuaPrimitive_NumbersAndPointersBoxToObject()
        {
            var L = NewState();

            L.pushinteger(42);
            Assert.Equal((object)42L, L.GetLua<object>(-1));
            L.pop(1);

            L.pushnumber(2.5);
            Assert.Equal((object)2.5, L.GetLua<object>(-1));
            L.pop(1);

            IntPtr p = new IntPtr(0x5678);
            L.pushlightuserdata(p);
            Assert.Equal((object)p.ToInt64(), L.GetLua<object>(-1));
            L.pop(1);

            lua.close(L);
        }

        [Fact]
        public void PushLua_NullString_RoundTrips()
        {
            var L = NewState();

            L.PushLua((string)null!);
            Assert.Null(L.GetLua<string>(-1));
            L.pop(1);

            lua.close(L);
        }

        [Fact]
        public void GetLuaPrimitive_BoolConvertsFromNumbers()
        {
            var L = NewState();

            L.pushinteger(1);
            Assert.True(L.GetLua<bool>(-1));
            L.pop(1);

            L.pushinteger(0);
            Assert.False(L.GetLua<bool>(-1));
            L.pop(1);

            L.pushnumber(2.5);
            Assert.True(L.GetLua<bool>(-1));
            L.pop(1);

            L.pushnumber(0.0);
            Assert.False(L.GetLua<bool>(-1));
            L.pop(1);

            L.pushboolean(true);
            Assert.Equal(1, L.GetLua<int>(-1));
            L.pop(1);

            lua.close(L);
        }

        [Fact]
        public void GetLuaPrimitive_ConvertsStringBoolAndLightUserData()
        {
            var L = NewState();

            L.pushlstringn(new CStringSpan("abc"));
            Assert.Equal("abc", L.GetLua<string>(-1));
            Assert.Equal("abc", L.GetLua<object>(-1));
            L.pop(1);

            L.pushboolean(true);
            Assert.True(L.GetLua<bool>(-1));
            Assert.Equal((object)1L, L.GetLua<object>(-1));
            L.pop(1);

            IntPtr p = new IntPtr(0x1234);
            L.pushlightuserdata(p);
            Assert.Equal(p, L.GetLua<IntPtr>(-1));
            L.pop(1);

            lua.close(L);
        }

        [Fact]
        public void GetRef_ConvertsPrimitiveSlots()
        {
            var L = NewState();

            L.pushinteger(42);
            Assert.Equal(42, L.GetRef<int>(-1, out _));
            Assert.Equal(42f, L.GetRef<float>(-1, out _));
            Assert.True(L.GetRef<bool>(-1, out _));
            L.pop(1);

            L.pushnumber(2.5);
            Assert.Equal(2.5f, L.GetRef<float>(-1, out _));
            Assert.Equal(2, L.GetRef<int>(-1, out _));
            L.pop(1);

            lua.close(L);
        }

        private sealed class Box
        {
            public int Value;
        }

        private sealed class MutableHashBox
        {
            public int Value;
            public int Hash;

            public MutableHashBox(int value, int hash)
            {
                Value = value;
                Hash = hash;
            }

            public override bool Equals(object? obj) => ReferenceEquals(this, obj);
            public override int GetHashCode() => Hash;
        }

        private sealed class OtherBox
        {
            public int Value;
        }

        [Fact]
        public void GetLua_OutOverload_PooledNullSucceedsForAllTypes()
        {
            var L = NewState();

            L.PushObject((object)null!, LuaTypeHandler.Get(typeof(object)));

            Assert.True(L.GetLua<object>(-1, out object? asObject));
            Assert.Null(asObject);
            Assert.True(L.GetLua<string>(-1, out string? asString));
            Assert.Null(asString);
            Assert.True(L.GetLua<Box>(-1, out Box? asBox));
            Assert.Null(asBox);
            Assert.True(L.GetLua<int>(-1, out int asInt));
            Assert.Equal(0, asInt);

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void GetLua_OutOverload_PooledWrongTypeFails()
        {
            var L = NewState();
            var obj = new Box { Value = 7 };

            L.PushObject(obj);

            Assert.True(L.GetLua<object>(-1, out object? asObject));
            Assert.Same(obj, asObject);
            Assert.False(L.GetLua<string>(-1, out string? asString));
            Assert.Null(asString);
            Assert.False(L.GetLua<OtherBox>(-1, out OtherBox? asOther));
            Assert.Null(asOther);

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void GetLua_OutOverload_NonPooledUserdataUsesStrictType()
        {
            var L = NewState();
            var obj = new Box { Value = 7 };

            L.PushUserData(obj, LuaTypeHandler.Get(typeof(Box)));

            Assert.True(L.GetLua<Box>(-1, out Box? asBox));
            Assert.Same(obj, asBox);
            Assert.False(L.GetLua<OtherBox>(-1, out OtherBox? asOther));
            Assert.Null(asOther);

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void PushObject_IdentityPool_IgnoresChangedObjectHashCode()
        {
            var L = NewState();
            var obj = new MutableHashBox(7, 1);

            L.PushObject(obj, LuaTypeHandler.Get(typeof(MutableHashBox)));
            IntPtr first = L.topointer(-1);

            obj.Hash = 999999;

            L.PushObject(obj, LuaTypeHandler.Get(typeof(MutableHashBox)));
            IntPtr second = L.topointer(-1);

            Assert.Equal(first, second);
            Assert.Same(obj, L.GetLua<MutableHashBox>(-1));

            L.pop(2);
            lua.close(L);
        }

        [Fact]
        public void PushObject_CachedGCRemovesObjectPoolEntry()
        {
            var L = NewState();
            var obj = new Box { Value = 7 };

            L.PushObject(obj);
            IntPtr id = L.topointer(-1);
            var pool = LuaGlobalAttachment.Get(L).ObjectPool;

            Assert.True(pool.TryGetPooled(L, -1, out _, out object cached));
            Assert.Same(obj, cached);
            Assert.Same(obj, pool.TryGet(id));

            L.pop(1);
            L.gc(2);

            Assert.Null(pool.TryGet(id));

            L.PushObject(obj);
            Assert.Same(obj, L.GetLua<Box>(-1));

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void PushObject_ExactType_UsesObjectPool()
        {
            var L = NewState();
            var obj = new Box { Value = 7 };

            L.PushObject(obj);
            IntPtr first = L.topointer(-1);
            L.PushObject(obj);
            IntPtr second = L.topointer(-1);

            Assert.Equal(first, second);
            Assert.Same(obj, L.GetLua<Box>(-1));

            L.pop(2);
            lua.close(L);
        }
    }
}
