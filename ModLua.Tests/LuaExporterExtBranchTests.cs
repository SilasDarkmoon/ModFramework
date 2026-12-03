using System;
using System.Runtime.InteropServices;
using Mod;
using Mod.LowLevel;
using Mod.Lua;
using Xunit;
using lua = Mod.Lua.LuaLib;

namespace Mod.Lua.Tests
{
    public class LuaExporterExtBranchTests
    {
        private sealed class TestClass
        {
            public int Value;
            public TestClass(int value) { Value = value; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IntPtrExtra
        {
            public IntPtr Value;
            public IntPtrExtra(IntPtr value) { Value = value; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Vec3
        {
            public float X, Y, Z;
            public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BigValue
        {
            public float X, Y, Z;
            public long Tail;
            public BigValue(float x, float y, float z, long tail) { X = x; Y = y; Z = z; Tail = tail; }
        }

        private enum ResolveTarget
        {
            From,
            Extra
        }

        private sealed class ProbeHandler : ILuaTypeHandler, IDisposable
        {
            private GCHandle _Handle;

            public lua.State L { get; }
            public Type T { get; }
            public PCString MetaName { get; }
            public bool? IsBlittable { get; }
            public bool IsMetaComplete => false;
            public IntPtr R => GCHandle.ToIntPtr(_Handle);

            public ProbeHandler(lua.State l, Type t, string metaName = "LuaExporterExtBranchProbe", bool? isBlittable = null)
            {
                L = l;
                T = t;
                MetaName = PCString.GetOrCreate(metaName);
                IsBlittable = isBlittable;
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

        private sealed class ProbeAdapter : ILuaTypeAdapter, IDisposable
        {
            private GCHandle _Handle;

            public lua.State L { get; }
            public Type T { get; }
            public Type InnerType { get; }
            public PCString MetaName { get; }
            public bool? IsBlittable { get; }
            public bool IsMetaComplete => false;
            public bool ShouldInheritExtraFields => false;
            public ResolveTarget Target { get; set; } = ResolveTarget.Extra;
            public object? OverrideObjval { get; set; }
            public int? OverrideDataSize { get; set; }
            public int ResolveCount { get; private set; }
            public IntPtr R => GCHandle.ToIntPtr(_Handle);

            public ProbeAdapter(lua.State l, Type t, Type innerType, string metaName = "LuaExporterExtBranchProbeAdapter", bool? isBlittable = null)
            {
                L = l;
                T = t;
                InnerType = innerType;
                MetaName = PCString.GetOrCreate(metaName);
                IsBlittable = isBlittable;
                _Handle = GCHandle.Alloc(this);
            }

            public void FillMetaTable(lua.State l) { }

            public ref byte Resolve(ref byte from, ref object objval, ref bool isobj, ref int dataSize, in byte ex)
            {
                ResolveCount++;
                if (OverrideObjval != null)
                {
                    objval = OverrideObjval;
                    isobj = true;
                    dataSize = IntPtr.Size;
                    return ref Ref.ConvertRef<object, byte>(ref objval);
                }
                if (OverrideDataSize.HasValue) dataSize = OverrideDataSize.Value;
                return ref (Target == ResolveTarget.Extra ? ref Ref.Unprotect(in ex) : ref from);
            }

            public Type AdapterExType => typeof(FieldOffset);

            public bool CalculateEx(Type typeEx, ref byte resultEx, in byte selfEx)
            {
                if (T != null && !T.IsValueType) return false;
                if (typeEx != typeof(FieldOffset)) return false;
                if (!Ref.IsEmpty(ref resultEx) && !Ref.IsEmpty(ref Ref.Unprotect(in selfEx)))
                {
                    Ref.ConvertRef<byte, int>(ref resultEx) += Ref.ConvertRef<byte, int>(ref Ref.Unprotect(in selfEx));
                }
                return true;
            }

            public int CallIndex(lua.State l, int id) => 0;
            public int CallNewIndex(lua.State l, int id) => 0;
            public int SearchMember(string key) => LuaExporter.SubMetaId_NoSuchField;

            public void Dispose()
            {
                if (_Handle.IsAllocated) _Handle.Free();
            }
        }

        [Fact]
        public void Address_ObjectNull_ReturnsObjvalRef()
        {
            var L = lua.newstate();
            using var handler = new ProbeHandler(L, typeof(TestClass));

            L.PushUserData((object)null!, handler);
            ref byte addr = ref L.GetUserDataAddress(-1, out object? objval, out bool isobj, out int dataSize);

            Assert.Null(objval);
            Assert.True(isobj);
            Assert.Equal(IntPtr.Size, dataSize);
            Assert.False(Ref.IsEmpty(ref addr));
            Assert.True(Ref.RefEquals(ref addr, ref Ref.ConvertRef<object?, byte>(ref objval)));
            Assert.Null(L.GetUserData<TestClass>(-1));
            Assert.Null(L.GetUserData<object>(-1));

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void Address_Object_ReferenceMatchAndMismatch()
        {
            var L = lua.newstate();
            using var handler = new ProbeHandler(L, typeof(TestClass));

            var obj = new TestClass(123);
            L.PushUserData(obj, handler);

            ref byte addr = ref L.GetUserDataAddress(-1, out object? objval, out bool isobj, out int dataSize);
            Assert.False(Ref.IsEmpty(ref addr));
            Assert.True(Ref.RefEquals(ref addr, ref Ref.ConvertRef<object, byte>(ref objval)));
            Assert.Same(obj, objval);
            Assert.True(isobj);
            Assert.Equal(IntPtr.Size, dataSize);

            Assert.Same(obj, L.GetUserData<object>(-1));
            Assert.Same(obj, L.GetUserData<TestClass>(-1));
            Assert.Null(L.GetUserData<string>(-1));
            Assert.Equal(0, L.GetUserData<int>(-1));

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void Ref_BoxedValueType_WritesIntoBox()
        {
            var L = lua.newstate();
            using var handler = new ProbeHandler(L, typeof(Vec3), isBlittable: false);

            object boxed = new Vec3(1, 2, 3);
            L.PushUserData(boxed, handler);

            ref byte addr = ref L.GetUserDataAddress(-1, out object? objval, out bool isobj, out int dataSize);
            Assert.False(Ref.IsEmpty(ref addr));
            Assert.True(Ref.RefEquals(ref addr, ref Ref.ConvertRef<object, byte>(ref objval)));
            Assert.Same(boxed, objval);
            Assert.True(isobj);
            Assert.Equal(IntPtr.Size, dataSize);

            ref var v = ref L.GetUserDataRef<Vec3>(-1, out _);
            v.X = 99f;

            Assert.Equal(99f, ((Vec3)boxed).X);
            Assert.Equal(99f, L.GetUserData<Vec3>(-1).X);
            Assert.Equal(default(BigValue), L.GetUserData<BigValue>(-1));

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void Ref_ValueType_ReferenceTargetsUseHandlerCopy()
        {
            var L = lua.newstate();
            using var handler = new ProbeHandler(L, typeof(Vec3), isBlittable: true);

            L.PushUserData(new Vec3(4, 5, 6), handler);

            ref byte addr = ref L.GetUserDataAddress(-1, out object? objval, out bool isobj, out int dataSize);
            Assert.Null(objval);
            Assert.False(isobj);
            Assert.Equal(UnsafeEx.RawSize<Vec3>(), dataSize);

            var asObject = L.GetUserData<object>(-1);
            var vec = Assert.IsType<Vec3>(asObject);
            Assert.Equal(4f, vec.X);
            Assert.Null(L.GetUserData<string>(-1));

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void Ref_ValueType_TypedHandlerAcceptsExactType()
        {
            var L = lua.newstate();
            using var handler = new ProbeHandler(L, typeof(Vec3), isBlittable: true);

            L.PushUserData(new Vec3(4, 5, 6), handler);

            var value = L.GetUserData<Vec3>(-1);
            Assert.Equal(4f, value.X);
            Assert.Equal(5f, value.Y);
            Assert.Equal(6f, value.Z);
            Assert.True(L.GetLua<Vec3>(-1, out Vec3 viaLua));
            Assert.Equal(4f, viaLua.X);

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void Ref_ValueType_TypedHandlerRequiresExactType()
        {
            var L = lua.newstate();
            using var bigHandler = new ProbeHandler(L, typeof(BigValue), isBlittable: true);
            using var smallHandler = new ProbeHandler(L, typeof(int), isBlittable: true);

            L.PushUserData(new BigValue(7, 8, 9, 1000), bigHandler);
            Assert.Equal(default(Vec3), L.GetUserData<Vec3>(-1));
            L.pop(1);

            L.PushUserData(5, smallHandler);
            Assert.Equal(0f, L.GetUserData<Vec3>(-1).X);
            L.pop(1);

            lua.close(L);
        }

        [Fact]
        public void Ref_ValueType_TypelessHandlerAllowsLargerSourceAndRejectsSmallerSource()
        {
            var L = lua.newstate();
            using var typelessHandler = new TypelessProbeHandler(L, "LuaExporterExtBranchTypelessValue");

            L.PushBlittable(new BigValue(7, 8, 9, 1000), typelessHandler);
            var smaller = L.GetUserData<Vec3>(-1);
            Assert.Equal(7f, smaller.X);
            Assert.Equal(8f, smaller.Y);
            Assert.Equal(9f, smaller.Z);
            L.pop(1);

            L.PushBlittable(5, typelessHandler);
            Assert.Equal(0f, L.GetUserData<Vec3>(-1).X);
            L.pop(1);

            using var boolHandler = new TypelessProbeHandler(L, "LuaExporterExtBranchTypelessValueBool");
            L.PushBlittable(new BigValue(7, 8, 9, 1000), boolHandler);
            Assert.True(L.GetLua<Vec3>(-1, out Vec3 got));
            Assert.Equal(7f, got.X);
            L.pop(1);

            L.PushBlittable(5, boolHandler);
            Assert.False(L.GetLua<Vec3>(-1, out _));
            L.pop(1);

            lua.close(L);
        }

        [Fact]
        public void Ref_ValueType_HandlerNullStillReadsExactSize()
        {
            var L = lua.newstate();

            IntPtr addr = L.newuserdata(LuaUserDataValueType<int>.Size);
            RawRef.Of(addr).GetRef<LuaUserDataValueType<int>>() = new LuaUserDataValueType<int>(42);

            ref byte data = ref L.GetUserDataAddress(-1, out object? objval, out bool isobj, out int dataSize);
            Assert.Null(objval);
            Assert.False(isobj);
            Assert.Equal(UnsafeEx.RawSize<int>(), dataSize);
            Assert.False(Ref.IsEmpty(ref data));

            Assert.Equal(42, L.GetUserData<int>(-1));
            Assert.Null(L.GetUserData<object>(-1));

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void Address_UnionRefInvalidSize_IsEmpty()
        {
            var L = lua.newstate();
            using var handler = new ProbeHandler(L, typeof(int));

            int allocated = LuaUserDataUnionRef.Size;
            IntPtr addr = L.newuserdata(allocated);
            RawRef.Of(addr).GetRef<LuaUserDataHeader>() =
                new LuaUserDataHeader(allocated - 1, LuaUserDataFlags.UnionRef, handler.R);

            ref byte data = ref L.GetUserDataAddress(-1, out object? objval, out bool isobj, out int dataSize);
            Assert.Null(objval);
            Assert.False(isobj);
            Assert.Equal(0, dataSize);
            Assert.True(Ref.IsEmpty(ref data));
            Assert.Equal(0, L.GetUserData<int>(-1));

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void Ref_UnionRef_ValidSizeAndReferenceValue()
        {
            var L = lua.newstate();
            using var intHandler = new ProbeHandler(L, typeof(int));
            using var objHandler = new ProbeHandler(L, typeof(TestClass));

            int source = 123;
            L.PushRef(new UnionRef<int>(ref source), intHandler);
            ref byte data = ref L.GetUserDataAddress(-1, out object? objval, out bool isobj, out int dataSize);
            Assert.Null(objval);
            Assert.False(isobj);
            Assert.Equal(-1, dataSize);
            Assert.False(Ref.IsEmpty(ref data));

            ref var r = ref L.GetUserDataRef<int>(-1, out _);
            r = 456;
            Assert.Equal(456, source);
            L.pop(1);

            object obj = new TestClass(999);
            L.PushRef(new UnionRef<object>(ref obj), objHandler);
            Assert.Same(obj, L.GetUserData<TestClass>(-1));
            Assert.Same(obj, L.GetUserData<object>(-1));
            Assert.Null(L.GetUserData<string>(-1));
            L.pop(1);

            using var typelessHandler = new TypelessProbeHandler(L, "LuaExporterExtBranchTypelessUnionRef");
            object obj2 = new TestClass(1001);
            L.PushRef(new UnionRef<object>(ref obj2), typelessHandler);
            Assert.Same(obj2, L.GetUserData<TestClass>(-1));
            Assert.Same(obj2, L.GetUserData<object>(-1));
            L.pop(1);

            lua.close(L);
        }

        [Fact]
        public void GetLua_OutOverload_ObjectUserdataUsesCurrentObjvalIsTBehavior()
        {
            var L = lua.newstate();
            using var objectHandler = new ProbeHandler(L, typeof(object));
            using var exactHandler = new ProbeHandler(L, typeof(TestClass));

            var obj = new TestClass(999);

            L.PushUserData(obj, objectHandler);
            Assert.True(L.GetLua<object>(-1, out object? asObject));
            Assert.Same(obj, asObject);
            Assert.True(L.GetLua<TestClass>(-1, out TestClass? asClass));
            Assert.Same(obj, asClass);
            Assert.False(L.GetLua<string>(-1, out string? asString));
            Assert.Null(asString);
            L.pop(1);

            L.PushUserData(obj, exactHandler);
            Assert.True(L.GetLua<object>(-1, out asObject));
            Assert.Same(obj, asObject);
            Assert.True(L.GetLua<TestClass>(-1, out asClass));
            Assert.Same(obj, asClass);
            Assert.False(L.GetLua<string>(-1, out asString));
            Assert.Null(asString);
            L.pop(1);

            lua.close(L);
        }

        [Fact]
        public void Ref_UnionRefObject_TypedHandler_NullReferenceReadsNull()
        {
            var L = lua.newstate();
            using var objHandler = new ProbeHandler(L, typeof(TestClass));

            object obj = null!;
            L.PushRef(new UnionRef<object>(ref obj), objHandler);

            Assert.True(L.GetLua<object>(-1, out object? gotObject));
            Assert.Null(gotObject);
            Assert.True(L.GetLua<TestClass>(-1, out TestClass? got));
            Assert.Null(got);
            Assert.True(L.GetUserData<object>(-1, out object? gotUserData));
            Assert.Null(gotUserData);

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void Ref_UnionRefObject_TypedHandler_ReturnsInternalObjectSlot()
        {
            var L = lua.newstate();
            using var objHandler = new ProbeHandler(L, typeof(TestClass));

            object obj = new TestClass(999);
            L.PushRef(new UnionRef<object>(ref obj), objHandler);

            ref TestClass r = ref L.GetRef<TestClass>(-1, out TestClass snapshot);
            Assert.Same(obj, snapshot);
            Assert.False(Ref.RefEquals(ref r, ref snapshot));

            var original = obj;
            var replacement = new TestClass(1001);
            r = replacement;

            Assert.Same(original, snapshot);
            Assert.Same(replacement, L.GetUserData<TestClass>(-1));
            Assert.Same(replacement, obj);

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void Address_AdapterNoExtra_UsesUnderlyingValueType()
        {
            var L = lua.newstate();
            using var vecHandler = new ProbeHandler(L, typeof(Vec3), isBlittable: true);
            using var adapterHandler = new ProbeAdapter(L, typeof(Vec3), typeof(Vec3), isBlittable: true);

            L.PushUserData(new Vec3(11, 22, 33), vecHandler);
            L.PushAdapter(-1, adapterHandler);

            ref byte data = ref L.GetUserDataAddress(-1, out object? objval, out bool isobj, out int dataSize);
            Assert.Null(objval);
            Assert.False(isobj);
            Assert.Equal(UnsafeEx.RawSize<Vec3>(), dataSize);
            Assert.False(Ref.IsEmpty(ref data));

            var got = L.GetUserData<Vec3>(-1);
            Assert.Equal(11f, got.X);
            Assert.Equal(22f, got.Y);
            Assert.Equal(33f, got.Z);

            L.pop(2);
            lua.close(L);
        }

        [Fact]
        public void Address_AdapterWithExtra_ResolveFromKeepsObjectHead()
        {
            var L = lua.newstate();
            using var objHandler = new ProbeHandler(L, typeof(TestClass));
            using var adapter = new ProbeAdapter(L, typeof(TestClass), typeof(TestClass))
            {
                Target = ResolveTarget.From
            };

            var target = new TestClass(1);
            L.PushUserData(target, objHandler);
            L.PushAdapter(-1, adapter, new IntPtrExtra(IntPtr.Zero));

            Assert.True(L.GetUserDataHeader(-1).UserDataSize > LuaUserDataHeader.Size);
            ref byte fromData = ref L.GetUserDataAddress(-1, out object? fromObj, out bool fromIsObj, out int fromSize);
            Assert.False(Ref.IsEmpty(ref fromData));
            Assert.True(Ref.RefEquals(ref fromData, ref Ref.ConvertRef<object, byte>(ref fromObj)));
            Assert.Same(target, fromObj);
            Assert.True(fromIsObj);
            Assert.Equal(IntPtr.Size, fromSize);
            Assert.Same(target, L.GetUserData<TestClass>(-1));
            Assert.True(adapter.ResolveCount > 0);

            L.pop(2);
            lua.close(L);
        }

        [Fact]
        public void Address_AdapterWithExtra_ResolveExtraCanReplaceObjectReference()
        {
            var L = lua.newstate();
            using var objHandler = new ProbeHandler(L, typeof(TestClass));
            var extra = new TestClass(777);
            using var adapter = new ProbeAdapter(L, typeof(TestClass), typeof(TestClass))
            {
                Target = ResolveTarget.Extra,
                OverrideObjval = extra
            };

            L.PushUserData(new TestClass(1), objHandler);
            L.PushAdapter(-1, adapter, new IntPtrExtra(IntPtr.Zero));

            ref byte data = ref L.GetUserDataAddress(-1, out object? objval, out bool isobj, out int dataSize);
            Assert.False(Ref.IsEmpty(ref data));
            Assert.True(Ref.RefEquals(ref data, ref Ref.ConvertRef<object?, byte>(ref objval)));
            Assert.Same(extra, objval);
            Assert.True(isobj);
            Assert.Equal(IntPtr.Size, dataSize);

            Assert.Same(extra, L.GetUserData<TestClass>(-1));
            Assert.True(adapter.ResolveCount > 0);

            GC.KeepAlive(extra);
            L.pop(2);
            lua.close(L);
        }

        private sealed class TypelessProbeAdapter : ILuaTypeAdapter, IDisposable
        {
            private GCHandle _Handle;

            public lua.State L { get; }
            public Type T => null!;
            public Type InnerType => null!;
            public PCString MetaName { get; }
            public bool? IsBlittable => true;
            public bool IsMetaComplete => false;
            public bool ShouldInheritExtraFields => false;
            public IntPtr R => GCHandle.ToIntPtr(_Handle);
            public int? OverrideDataSize { get; set; }

            public TypelessProbeAdapter(lua.State l, string metaName)
            {
                L = l;
                MetaName = PCString.GetOrCreate(metaName);
                _Handle = GCHandle.Alloc(this);
            }

            public void FillMetaTable(lua.State l) { }
            public ref byte Resolve(ref byte from, ref object objval, ref bool isobj, ref int dataSize, in byte ex)
            {
                dataSize = OverrideDataSize ?? UnsafeEx.RawSize<int>();
                return ref Ref.Unprotect(in ex);
            }

            public Type AdapterExType => typeof(FieldOffset);

            public bool CalculateEx(Type typeEx, ref byte resultEx, in byte selfEx)
            {
                if (T != null && !T.IsValueType) return false;
                if (typeEx != typeof(FieldOffset)) return false;
                if (!Ref.IsEmpty(ref resultEx) && !Ref.IsEmpty(ref Ref.Unprotect(in selfEx)))
                {
                    Ref.ConvertRef<byte, int>(ref resultEx) += Ref.ConvertRef<byte, int>(ref Ref.Unprotect(in selfEx));
                }
                return true;
            }

            public int CallIndex(lua.State l, int id) => 0;
            public int CallNewIndex(lua.State l, int id) => 0;
            public int SearchMember(string key) => LuaExporter.SubMetaId_NoSuchField;

            public void Dispose()
            {
                if (_Handle.IsAllocated) _Handle.Free();
            }
        }

        [Fact]
        public void Ref_AdapterWithExtra_TypelessHandlerUsesRawSize()
        {
            var L = lua.newstate();
            using var vecHandler = new ProbeHandler(L, typeof(Vec3), isBlittable: true);
            using var adapter = new TypelessProbeAdapter(L, "LuaExporterExtBranchTypelessAdapter");

            L.PushUserData(new Vec3(1, 2, 3), vecHandler);
            L.PushAdapter(-1, adapter, 5);

            Assert.Equal(5, L.GetUserData<int>(-1));

            L.pop(2);
            lua.close(L);
        }

        [Fact]
        public void Ref_AdapterWithExtra_TypelessHandlerRejectsDataSizeJustBelowTarget()
        {
            var L = lua.newstate();
            using var vecHandler = new ProbeHandler(L, typeof(Vec3), isBlittable: true);
            using var adapter = new TypelessProbeAdapter(L, "LuaExporterExtBranchTypelessAdapterTooSmall")
            {
                OverrideDataSize = UnsafeEx.RawSize<Vec3>() - 1
            };

            L.PushUserData(new Vec3(1, 2, 3), vecHandler);
            L.PushAdapter(-1, adapter, 5);

            Assert.Equal(default(Vec3), L.GetUserData<Vec3>(-1));

            L.pop(2);
            lua.close(L);
        }

        [Fact]
        public void Ref_AdapterWithExtra_TypedHandlerRequiresExactType()
        {
            var L = lua.newstate();
            using var vecHandler = new ProbeHandler(L, typeof(Vec3), isBlittable: true);
            using var adapter = new ProbeAdapter(L, typeof(Vec3), typeof(Vec3))
            {
                Target = ResolveTarget.Extra,
                OverrideDataSize = UnsafeEx.RawSize<int>()
            };

            L.PushUserData(new Vec3(1, 2, 3), vecHandler);
            L.PushAdapter(-1, adapter, 5);

            Assert.Null(L.GetUserData<object>(-1));
            Assert.Equal(0, L.GetUserData<int>(-1));
            Assert.True(adapter.ResolveCount > 0);

            L.pop(2);
            lua.close(L);
        }
    }
}
