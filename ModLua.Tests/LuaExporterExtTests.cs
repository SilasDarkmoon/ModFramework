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
    public class LuaExporterExtTests
    {
        private sealed class TestObject
        {
            public int Value;
            public TestObject(int value) { Value = value; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Vec3
        {
            public float X, Y, Z;
            public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SameSizeStruct
        {
            public float A, B, C;
            public SameSizeStruct(float a, float b, float c) { A = a; B = b; C = c; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Vec3Plus
        {
            public float X, Y, Z;
            public long Tail;
            public Vec3Plus(float x, float y, float z, long tail) { X = x; Y = y; Z = z; Tail = tail; }
        }

        private sealed class BasicTypeHandler : ILuaTypeHandler, IDisposable
        {
            private GCHandle _Handle;

            public lua.State L { get; }
            public Type T { get; }
            public PCString MetaName { get; }
            public bool? IsBlittable { get; set; }
            public bool IsMetaComplete => false;
            public int FillCount { get; private set; }

            public IntPtr R => GCHandle.ToIntPtr(_Handle);

            public BasicTypeHandler(lua.State l, Type t, string metaName, bool? isBlittable = null)
            {
                L = l;
                T = t;
                MetaName = PCString.GetOrCreate(metaName);
                IsBlittable = isBlittable;
                _Handle = GCHandle.Alloc(this);
            }

            public void FillMetaTable(lua.State l)
            {
                FillCount++;
            }

            public int CallIndex(lua.State l, int id) => 0;
            public int CallNewIndex(lua.State l, int id) => 0;
            public int SearchMember(string key) => LuaExporter.SubMetaId_NoSuchField;

            public void Dispose()
            {
                if (_Handle.IsAllocated) _Handle.Free();
            }
        }

        private sealed class TypelessBasicHandler : ILuaTypeHandler, IDisposable
        {
            private GCHandle _Handle;

            public lua.State L { get; }
            public Type T => null!;
            public PCString MetaName { get; }
            public bool? IsBlittable => true;
            public bool IsMetaComplete => false;
            public IntPtr R => GCHandle.ToIntPtr(_Handle);

            public TypelessBasicHandler(lua.State l, string metaName)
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

        private sealed class BasicAdapter : ILuaTypeAdapter, IDisposable
        {
            private GCHandle _Handle;

            public lua.State L { get; }
            public Type T { get; }
            public Type InnerType { get; }
            public PCString MetaName { get; }
            public bool? IsBlittable { get; }
            public bool IsMetaComplete => false;
            public bool ShouldInheritExtraFields => false;
            public int ResolveCount { get; private set; }

            public IntPtr R => GCHandle.ToIntPtr(_Handle);

            public BasicAdapter(lua.State l, Type t, Type innerType, string metaName, bool? isBlittable = null)
            {
                L = l;
                T = t;
                InnerType = innerType;
                MetaName = PCString.GetOrCreate(metaName);
                IsBlittable = isBlittable;
                _Handle = GCHandle.Alloc(this);
            }

            public void FillMetaTable(lua.State l)
            {
            }

            public ref byte Resolve(ref byte from, ref object objval, ref bool isobj, ref int dataSize, in byte ex)
            {
                ResolveCount++;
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

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference<TestObject> PushEphemeralObject(lua.State L, BasicTypeHandler handler)
        {
            var obj = new TestObject(7);
            L.PushUserData(obj, handler);
            return new WeakReference<TestObject>(obj);
        }

        [Fact]
        public void PushUserData_Object_RoundTrips()
        {
            var L = lua.newstate();
            using var handler = new BasicTypeHandler(L, typeof(TestObject), "LuaExporterExtTests.Object");

            var obj = new TestObject(7);
            L.PushUserData(obj, handler);

            Assert.Equal(lua.TUSERDATA, L.type(-1));
            Assert.Same(handler, L.GetUserDataTypeHandler(-1));
            Assert.Equal(typeof(TestObject), L.GetUserDataType(-1));
            Assert.Equal(1, handler.FillCount);

            var ud = L.GetUserData(-1);
            Assert.Equal(LuaUserDataFlags.Object, ud.Header.Flags & LuaUserDataFlags.UserDataKind);
            Assert.Equal(LuaUserData.Size, ud.Header.UserDataSize);
            Assert.IsType<TestObject>(ud.TargetObject);
            Assert.IsType<TestObject>(L.GetUserData<TestObject>(-1));

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void ReferenceTypeLookup_MatchesObjectType()
        {
            var L = lua.newstate();
            using var handler = new BasicTypeHandler(L, typeof(TestObject), "LuaExporterExtTests.RefTypeMatch");

            var obj = new TestObject(321);
            L.PushUserData(obj, handler);

            Assert.Same(obj, L.GetUserData<object>(-1));
            Assert.Same(obj, L.GetUserData<TestObject>(-1));
            Assert.Null(L.GetUserData<string>(-1));
            Assert.Equal(0, L.GetUserData<int>(-1));

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void PushUserData_Object_GcFreesHandle()
        {
            var L = lua.newstate();
            using var handler = new BasicTypeHandler(L, typeof(TestObject), "LuaExporterExtTests.ObjectGc");

            var weak = PushEphemeralObject(L, handler);
            L.pop(1);
            L.gc(2);
            for (int i = 0; i < 5; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }

            Assert.False(weak.TryGetTarget(out _));
            lua.close(L);
        }

        [Fact]
        public void PushUserData_SameMetatable_OnlyFillsOnce()
        {
            var L = lua.newstate();
            using var handler = new BasicTypeHandler(L, typeof(TestObject), "LuaExporterExtTests.ObjectOnce");

            L.PushUserData(new TestObject(1), handler);
            L.PushUserData(new TestObject(2), handler);

            Assert.Equal(1, handler.FillCount);
            Assert.Equal(2, L.GetUserData<TestObject>(-1)!.Value);
            L.pop(2);
            lua.close(L);
        }

        [Fact]
        public void PushUserDataGeneric_Blittable_ReadsValueAndRef()
        {
            var L = lua.newstate();
            using var handler = new BasicTypeHandler(L, typeof(Vec3), "LuaExporterExtTests.Vec3", true);
            var value = new Vec3(1, 2, 3);

            L.PushUserData(value, handler);

            Assert.Equal(LuaUserDataFlags.ValueType, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);
            Assert.Equal(LuaUserDataValueType<Vec3>.Size, L.GetUserDataHeader(-1).UserDataSize);
            Assert.Same(handler, L.GetUserDataTypeHandler(-1));

            var got = L.GetUserData<Vec3>(-1);
            Assert.Equal(1f, got.X);
            Assert.Equal(2f, got.Y);
            Assert.Equal(3f, got.Z);

            ref var r = ref L.GetUserDataRef<Vec3>(-1, out _);
            r.X = 99f;
            Assert.Equal(99f, L.GetUserData<Vec3>(-1).X);

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void BoxedValueType_PushedAsObject_ReadsAsValueType()
        {
            var L = lua.newstate();
            using var handler = new BasicTypeHandler(L, typeof(Vec3), "LuaExporterExtTests.BoxedValueType", false);

            object boxed = new Vec3(11, 22, 33);
            L.PushUserData(boxed, handler);

            Assert.Equal(LuaUserDataFlags.Object, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);
            Assert.Equal(IntPtr.Size, L.GetUserDataHeader(-1).UserDataSize - LuaUserDataHeader.Size);

            var got = L.GetUserData<Vec3>(-1);
            Assert.Equal(11f, got.X);
            Assert.Equal(22f, got.Y);
            Assert.Equal(33f, got.Z);

            Assert.Equal(default(SameSizeStruct), L.GetUserData<SameSizeStruct>(-1));
            Assert.Equal(0, L.GetUserData<int>(-1));

            ref var byRef = ref L.GetUserDataRef<Vec3>(-1, out var refValue);
            Assert.Equal(11f, refValue.X);
            byRef.X = 999f;
            Assert.Equal(999f, L.GetUserData<Vec3>(-1).X);
            Assert.Equal(999f, ((Vec3)boxed).X);

            L.pop(1);
            L.gc(2);
            lua.close(L);
        }

        [Fact]
        public void PushUserDataGeneric_NonBlittable_FallsBackToObject()
        {
            var L = lua.newstate();
            using var handler = new BasicTypeHandler(L, typeof(string), "LuaExporterExtTests.String", false);

            L.PushUserData("abc", handler);

            Assert.Equal(LuaUserDataFlags.Object, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);
            Assert.Equal("abc", L.GetUserData<string>(-1));
            Assert.Equal("abc", L.GetUserData<object>(-1));
            Assert.Null(L.GetUserData<TestObject>(-1));
            Assert.Same(handler, L.GetUserDataTypeHandler(-1));

            L.pop(1);
            L.gc(2);
            lua.close(L);
        }

        [Fact]
        public void PushAdapter_ReadsThroughUserValue()
        {
            var L = lua.newstate();
            using var objHandler = new BasicTypeHandler(L, typeof(TestObject), "LuaExporterExtTests.AdapterObject");
            using var adapterHandler = new BasicAdapter(L, typeof(TestObject), typeof(TestObject), "LuaExporterExtTests.Adapter");

            var obj = new TestObject(123);
            L.PushUserData(obj, objHandler);
            L.PushAdapter(-1, adapterHandler);

            Assert.Equal(LuaUserDataFlags.Adapter, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);
            Assert.Same(adapterHandler, L.GetUserDataTypeHandler(-1));
            Assert.Equal(typeof(TestObject), L.GetUserDataType(-1));
            Assert.Same(obj, L.GetUserData<TestObject>(-1));

            L.pop(2);
            L.gc(2);
            lua.close(L);
        }

        [Fact]
        public void PushAdapterExtra_ResolvesThroughExtraData()
        {
            var L = lua.newstate();
            using var vecHandler = new BasicTypeHandler(L, typeof(Vec3), "LuaExporterExtTests.ExtraAdapterVec", true);
            using var adapter = new BasicAdapter(L, typeof(Vec3), typeof(Vec3), "LuaExporterExtTests.ExtraAdapter", true);

            L.PushUserData(new Vec3(1, 2, 3), vecHandler);
            L.PushAdapter(-1, adapter, new Vec3(10, 20, 30));

            Assert.Equal(LuaUserDataFlags.Adapter, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);
            Assert.Equal(LuaUserDataAdapter<Vec3>.Size, L.GetUserDataHeader(-1).UserDataSize);
            Assert.Same(adapter, L.GetUserDataTypeHandler(-1));

            var resolved = L.GetUserData<Vec3>(-1);
            Assert.Equal(10f, resolved.X);
            Assert.Equal(20f, resolved.Y);
            Assert.Equal(30f, resolved.Z);
            Assert.True(adapter.ResolveCount > 0);

            L.pop(2);
            lua.close(L);
        }

        [Fact]
        public void PushRefGeneric_ReadsAndMutatesByRef()
        {
            var L = lua.newstate();
            using var handler = new BasicTypeHandler(L, typeof(int), "LuaExporterExtTests.RefInt");
            int source = 42;
            var r = new UnionRef<int>(ref source);

            L.PushRef(r, handler);

            Assert.Equal(LuaUserDataFlags.UnionRef, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);
            Assert.Equal(LuaUserDataUnionRef<int>.Size, L.GetUserDataHeader(-1).UserDataSize);
            Assert.Same(handler, L.GetUserDataTypeHandler(-1));
            Assert.Equal(42, L.GetUserData<int>(-1));

            var ur = L.GetUserDataUnionRef(-1);
            Assert.Equal(42, ur.R.GetValue<int>());

            ref var rr = ref L.GetUserDataRef<int>(-1, out _);
            rr = 4242;

            Assert.Equal(4242, L.GetUserData<int>(-1));
            Assert.Equal(4242, source);

            L.pop(1);
            L.gc(2);
            lua.close(L);
        }

        [Fact]
        public void PushRefNonGeneric_ReadsValue()
        {
            var L = lua.newstate();
            using var handler = new BasicTypeHandler(L, typeof(int), "LuaExporterExtTests.RefIntNonGeneric");
            int source = 777;
            var r = new UnionRef(UnionRef.RefType.Tracking);
            r.SetRef(ref source);

            L.PushRef(r, handler);

            Assert.Equal(LuaUserDataFlags.UnionRef, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);
            Assert.Equal(777, L.GetUserData<int>(-1));

            L.pop(1);
            L.gc(2);
            lua.close(L);
        }

        [Fact]
        public void ValueTypeLookup_TypedHandlerRequiresExactType()
        {
            var L = lua.newstate();
            using var handler = new BasicTypeHandler(L, typeof(Vec3), "LuaExporterExtTests.SameSize", true);

            L.PushUserData(new Vec3(1, 2, 3), handler);

            Assert.Equal(LuaUserDataValueType<Vec3>.Size, LuaUserDataValueType<SameSizeStruct>.Size);
            Assert.Equal(default(SameSizeStruct), L.GetUserData<SameSizeStruct>(-1));

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void ValueTypeLookup_TypelessHandlerUsesSizeOnly()
        {
            var L = lua.newstate();
            using var handler = new TypelessBasicHandler(L, "LuaExporterExtTests.SameSizeTypeless");

            L.PushBlittable(new Vec3(1, 2, 3), handler);

            Assert.Equal(LuaUserDataValueType<Vec3>.Size, LuaUserDataValueType<SameSizeStruct>.Size);
            var other = L.GetUserData<SameSizeStruct>(-1);
            Assert.Equal(1f, other.A);
            Assert.Equal(2f, other.B);
            Assert.Equal(3f, other.C);

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void ValueTypeLookup_TypedHandlerRejectsLargerSource()
        {
            var L = lua.newstate();
            using var handler = new BasicTypeHandler(L, typeof(Vec3Plus), "LuaExporterExtTests.LargerValue", true);

            L.PushUserData(new Vec3Plus(7, 8, 9, 123456), handler);

            Assert.Equal(default(Vec3), L.GetUserData<Vec3>(-1));

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void ValueTypeLookup_TypelessHandlerAllowsLargerSource()
        {
            var L = lua.newstate();
            using var handler = new TypelessBasicHandler(L, "LuaExporterExtTests.LargerValueTypeless");

            L.PushBlittable(new Vec3Plus(7, 8, 9, 123456), handler);

            var got = L.GetUserData<Vec3>(-1);
            Assert.Equal(7f, got.X);
            Assert.Equal(8f, got.Y);
            Assert.Equal(9f, got.Z);

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void ValueTypeMismatch_ReturnsDefault()
        {
            var L = lua.newstate();
            using var vecHandler = new BasicTypeHandler(L, typeof(Vec3), "LuaExporterExtTests.WrongKindVec", true);
            using var intHandler = new BasicTypeHandler(L, typeof(int), "LuaExporterExtTests.WrongKindInt", true);

            L.PushUserData(new Vec3(1, 2, 3), vecHandler);
            Assert.Equal(0, L.GetUserData<int>(-1));
            L.pop(1);

            L.PushUserData(5, intHandler);
            Assert.Equal(0f, L.GetUserData<Vec3>(-1).X);
            L.pop(1);

            lua.close(L);
        }

        [Fact]
        public void TooSmallSource_WithTypelessHandler_ReturnsDefault()
        {
            var L = lua.newstate();
            using var handler = new TypelessBasicHandler(L, "LuaExporterExtTests.TooSmallTypeless");

            L.PushBlittable(5, handler);
            Assert.Equal(0f, L.GetUserData<Vec3>(-1).X);
            L.pop(1);

            lua.close(L);
        }
    }
}
