using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Mod;
using Mod.LowLevel;
using Mod.Lua;
using Xunit;
using lua = Mod.Lua.LuaLib;

namespace Mod.Lua.Tests
{
    public class LuaGetRefUnionRefProbeTests
    {
        private sealed class ProbeClass
        {
            public int Value;
            public ProbeClass(int value) { Value = value; }
        }

        private sealed class TypelessProbeHandler : ILuaTypeHandler, IDisposable
        {
            private GCHandle _Handle;
            public lua.State L { get; }
            public Type T => null!;
            public PCString MetaName { get; }
            public bool? IsBlittable => true;
            public bool IsMetaComplete => false;
            public IntPtr R => GCHandle.ToIntPtr(_Handle);

            public TypelessProbeHandler(lua.State l, string metaName)
            {
                L = l;
                MetaName = PCString.GetOrCreate(metaName);
                _Handle = GCHandle.Alloc(this);
            }

            public void FillMetaTable(lua.State l) { }
            public int CallIndex(lua.State l, int id) => 0;
            public int CallNewIndex(lua.State l, int id) => 0;
            public int SearchMember(string key) => LuaExporter.SubMetaId_NoSuchField;

            public void Dispose()
            {
                if (_Handle.IsAllocated) _Handle.Free();
            }
        }

        private sealed class ProbeHandler : ILuaTypeHandler, IDisposable
        {
            private GCHandle _Handle;
            public lua.State L { get; }
            public Type T { get; }
            public PCString MetaName { get; }
            public bool? IsBlittable => true;
            public bool IsMetaComplete => false;
            public IntPtr R => GCHandle.ToIntPtr(_Handle);

            public ProbeHandler(lua.State l, Type t)
            {
                L = l;
                T = t;
                MetaName = PCString.GetOrCreate("LuaGetRefUnionRefProbe." + t.FullName);
                _Handle = GCHandle.Alloc(this);
            }

            public void FillMetaTable(lua.State l) { }
            public int CallIndex(lua.State l, int id) => 0;
            public int CallNewIndex(lua.State l, int id) => 0;
            public int SearchMember(string key) => LuaExporter.SubMetaId_NoSuchField;

            public void Dispose()
            {
                if (_Handle.IsAllocated) _Handle.Free();
            }
        }

        [Fact]
        public void UnionRefObject_Null_TypedVsTypeless_Probe()
        {
            var L = lua.newstate();

            using var typedHandler = new ProbeHandler(L, typeof(ProbeClass));
            object typedObj = null!;
            L.PushRef(new UnionRef<object>(ref typedObj), typedHandler);

            ref byte typedAddr = ref L.GetUserDataAddress(-1,
                out object typedObjval,
                out bool typedIsObj,
                out int typedDataSize);

            Assert.Null(typedObjval);
            Assert.True(typedIsObj);
            Assert.Equal(-1, typedDataSize);
            Assert.True(Ref.RefEquals(ref typedAddr, ref Ref.ConvertRef<object, byte>(ref typedObj)));
            Assert.True(L.GetLua<object>(-1, out object? typedAsObject));
            Assert.Null(typedAsObject);
            Assert.True(L.GetLua<ProbeClass>(-1, out ProbeClass? typedAsClass));
            Assert.Null(typedAsClass);
            Assert.True(L.GetUserData<object>(-1, out object? typedUserData));
            Assert.Null(typedUserData);

            L.pop(1);

            using var typelessHandler = new TypelessProbeHandler(L, "LuaGetRefUnionRefProbe.NullTypeless");
            object typelessObj = null!;
            L.PushRef(new UnionRef<object>(ref typelessObj), typelessHandler);

            ref byte typelessAddr = ref L.GetUserDataAddress(-1,
                out object typelessObjval,
                out bool typelessIsObj,
                out int typelessDataSize);

            Assert.Null(typelessObjval);
            Assert.False(typelessIsObj);
            Assert.Equal(-1, typelessDataSize);
            Assert.True(Ref.RefEquals(ref typelessAddr, ref Ref.ConvertRef<object, byte>(ref typelessObj)));
            Assert.True(L.GetLua<object>(-1, out object? typelessAsObject));
            Assert.Null(typelessAsObject);
            Assert.True(L.GetLua<ProbeClass>(-1, out ProbeClass? typelessAsClass));
            Assert.Null(typelessAsClass);
            Assert.True(L.GetUserData<object>(-1, out object? typelessUserData));
            Assert.Null(typelessUserData);

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void GetRef_TypedUnionRefObject_NoPriorGetAddress_Probe()
        {
            var L = lua.newstate();
            using var handler = new ProbeHandler(L, typeof(ProbeClass));

            object obj = new ProbeClass(999);
            L.PushRef(new UnionRef<object>(ref obj), handler);

            ref ProbeClass r = ref L.GetRef<ProbeClass>(-1, out ProbeClass snapshot);

            Assert.Equal(999, snapshot.Value);
            Assert.True(Ref.RefEquals(ref r, ref Ref.ConvertRef<object, ProbeClass>(ref obj)));
            Assert.False(Ref.RefEquals(ref r, ref snapshot));

            var replacement = new ProbeClass(1001);
            r = replacement;

            Assert.Same(replacement, obj);
            Assert.Equal(1001, ((ProbeClass)obj).Value);
            Assert.Equal(999, snapshot.Value);
            Assert.Equal(1001, L.GetUserData<ProbeClass>(-1).Value);
            Assert.Equal(1001, L.GetLua<ProbeClass>(-1).Value);

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void GetRef_TypedUnionRefObject_AddressProbe()
        {
            var L = lua.newstate();
            using var handler = new ProbeHandler(L, typeof(ProbeClass));

            object obj = new ProbeClass(999);
            L.PushRef(new UnionRef<object>(ref obj), handler);

            ref byte rawAddr = ref L.GetAddress(-1,
                out int luatype,
                out object rawObjval,
                out bool rawIsObj,
                out long ival,
                out double nval);

            ref ProbeClass r = ref L.GetRef<ProbeClass>(-1, out ProbeClass snapshot);

            Assert.Equal(lua.TUSERDATA, luatype);
            Assert.True(rawIsObj);
            Assert.IsType<ProbeClass>(rawObjval);
            Assert.Equal(999, ((ProbeClass)rawObjval).Value);
            Assert.Equal(999, snapshot.Value);
            Assert.True(Ref.RefEquals(ref rawAddr, ref Ref.ConvertRef<object, byte>(ref obj)));
            Assert.True(Ref.RefEquals(ref r, ref Ref.ConvertRef<object, ProbeClass>(ref obj)));
            Assert.False(Ref.RefEquals(ref r, ref snapshot));

            var replacement = new ProbeClass(1001);
            r = replacement;

            Assert.Same(replacement, Ref.ConvertRef<byte, object>(ref rawAddr));
            Assert.Equal(1001, ((ProbeClass)obj).Value);
            Assert.Equal(999, snapshot.Value);
            Assert.Equal(1001, L.GetLua<ProbeClass>(-1).Value);
            Assert.Equal(1001, L.GetUserData<ProbeClass>(-1).Value);
            Assert.Equal(1001, L.GetUserDataRef<ProbeClass>(-1, out _).Value);

            Assert.True(
                Ref.RefEquals<byte>(ref Unsafe.As<ProbeClass, byte>(ref r), ref rawAddr) ||
                Ref.RefEquals(ref r, ref Ref.ConvertRef<object, ProbeClass>(ref obj)));

            L.pop(1);
            lua.close(L);
        }
    }
}
