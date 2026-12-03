using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Mod;
using Mod.LowLevel;
using Mod.Lua;
using Xunit;
using lua = Mod.Lua.LuaLib;

namespace Mod.Lua.Tests
{
    public class LuaExporterSemanticsMatrixTests
    {
        private interface IMatrixBox
        {
            int Value { get; }
        }

        private class MatrixBaseBox
        {
            public int Value;
        }

        private sealed class MatrixDerivedBox : MatrixBaseBox, IMatrixBox
        {
            int IMatrixBox.Value => Value;
        }

        private sealed class MatrixLeaf
        {
            public int Value;
            public MatrixLeaf(int value = 0) { Value = value; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MatrixNested
        {
            public int A;
            public float B;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MatrixValue
        {
            public int A;
            public int B;
            public MatrixValue(int a, int b) { A = a; B = b; }
        }

        private class MatrixFieldRoot
        {
            public int IntValue = 7;
            public string Name = "before";
            public MatrixLeaf Leaf = new MatrixLeaf(9);
            public MatrixNested Nested;
        }

        private sealed class MatrixGenericRoot : MatrixFieldRoot
        {
        }

        private sealed class MatrixCommonRoot : MatrixFieldRoot
        {
        }

        private sealed class MatrixTypeHandler : ILuaTypeHandler, IDisposable
        {
            private GCHandle _Handle;
            public lua.State L { get; }
            public Type T { get; }
            public PCString? MetaName { get; }
            public bool? IsBlittable { get; }
            public bool IsMetaComplete => false;
            public IntPtr R => GCHandle.ToIntPtr(_Handle);
            public int FillCount { get; private set; }

            public MatrixTypeHandler(lua.State l, Type t, string? metaName, bool? isBlittable = null)
            {
                L = l;
                T = t;
                MetaName = metaName == null ? null : PCString.GetOrCreate(metaName);
                IsBlittable = isBlittable;
                _Handle = GCHandle.Alloc(this);
            }

            public void FillMetaTable(lua.State l) => FillCount++;
            public int CallIndex(lua.State l, int id) => 0;
            public int CallNewIndex(lua.State l, int id) => 0;
            public int SearchMember(string key) => LuaExporter.SubMetaId_NoSuchField;

            public void Dispose()
            {
                if (_Handle.IsAllocated) _Handle.Free();
            }
        }

        private sealed class MatrixAdapter : ILuaTypeAdapter, IDisposable
        {
            private GCHandle _Handle;
            public lua.State L { get; }
            public Type T { get; }
            public PCString? MetaName { get; }
            public bool? IsBlittable { get; }
            public bool IsMetaComplete => false;
            public bool ShouldInheritExtraFields => false;
            public IntPtr R => GCHandle.ToIntPtr(_Handle);

            public bool UseFrom;
            public object? OverrideObjval;
            public bool? OverrideIsObj;
            public int? OverrideDataSize;
            public int ResolveCount { get; private set; }

            public MatrixAdapter(lua.State l, Type t, string? metaName, bool? isBlittable = null)
            {
                L = l;
                T = t;
                MetaName = metaName == null ? null : PCString.GetOrCreate(metaName);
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
                    isobj = OverrideIsObj ?? true;
                    dataSize = OverrideDataSize ?? IntPtr.Size;
                    return ref Ref.ConvertRef<object, byte>(ref objval);
                }
                if (OverrideIsObj.HasValue) isobj = OverrideIsObj.Value;
                if (OverrideDataSize.HasValue) dataSize = OverrideDataSize.Value;
                return ref (UseFrom ? ref from : ref Ref.Unprotect(in ex));
            }

            public Type AdapterExType => typeof(FieldOffset);

            public bool CalculateEx(Type typeEx, ref byte resultEx, in byte selfEx)
            {
                if (T != null && !T.IsValueType) return false;
                if (typeEx != typeof(FieldOffset)) return false;
                Ref.ConvertRef<byte, int>(ref resultEx) += Ref.ConvertRef<byte, int>(ref Ref.Unprotect(in selfEx));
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

        private static lua.State NewState()
        {
            var L = lua.newstate();
            L.openselectedlibs(-1, 0);
            return L;
        }

        private static void RunVoid(lua.State L, string script)
        {
            Assert.Equal(LuaTestUtil.LUA_OK, LuaTestUtil.DoString(L.L, script));
        }

        private static T RunValue<T>(lua.State L, string script)
        {
            Assert.Equal(LuaTestUtil.LUA_OK, LuaTestUtil.DoString(L.L, script));
            T value = L.GetLua<T>(-1);
            L.pop(1);
            return value;
        }

        private static void SetGlobalObject(lua.State L, object obj, string name)
        {
            L.PushObject(obj);
            L.setglobal(PCString.GetOrCreate(name).CString);
        }

        private static void ForceCommonIndexer(Type ownerType, string fieldName)
        {
            var handler = LuaTypeHandler.Get(ownerType);
            var fi = ownerType.GetField(fieldName, BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(fi);

            lock (handler._IndexerList)
            {
                var info = new LuaTypeHandler.IndexerInfo
                {
                    Indexer = new LuaTypeHandler.FieldIndexerCommon(fi!),
                    Callable = null
                };
                if (handler._IndexerMap.TryGetValue(fieldName, out int id))
                {
                    handler._IndexerList[id] = info;
                }
                else
                {
                    id = handler._IndexerList.Count;
                    handler._IndexerMap[fieldName] = id;
                    handler._IndexerList.Add(info);
                }
            }
        }

        private static void AssertIndexerIs(Type ownerType, string fieldName, bool common)
        {
            var handler = LuaTypeHandler.Get(ownerType);
            int id = handler._IndexerMap[fieldName];
            Type indexerType = handler._IndexerList[id].Indexer!.GetType();
            if (common)
            {
                Assert.Equal(typeof(LuaTypeHandler.FieldIndexerCommon), indexerType);
            }
            else
            {
                Assert.True(indexerType.IsGenericType);
                Assert.Equal(typeof(LuaTypeHandler.FieldIndexer<>), indexerType.GetGenericTypeDefinition());
            }
        }

        private static int RawMetaFieldType(lua.State L, int index, string key)
        {
            if (!L.getmetatable(index)) return lua.TNONE;
            L.pushlstringn(new CStringSpan(key));
            L.rawget(-2);
            int type = L.type(-1);
            L.pop(2);
            return type;
        }

        private static void AssertRoundTrip<T>(lua.State L, T value)
        {
            L.PushLua(value);
            Assert.Equal(value, L.GetLua<T>(-1));
            L.pop(1);
        }

        // 1. FieldIndexer failure branches: generic path

        [Fact]
        public void GenericFieldIndexer_FailureBranches_AreRejected()
        {
            var L = NewState();
            var root = new MatrixGenericRoot();
            var originalLeaf = root.Leaf;

            SetGlobalObject(L, root, "root");
            SetGlobalObject(L, originalLeaf, "wrongLeaf");
            object wrongBoxed = 1.5;
            L.PushRef(new UnionRef<object>(ref wrongBoxed), LuaTypeHandler.Get(typeof(object)));
            L.setglobal(PCString.GetOrCreate("wrongBoxed").CString);

            RunVoid(L, @"
root.IntValue = nil
root.IntValue = ""bad""
root.IntValue = wrongBoxed
root.IntValue = wrongLeaf
root.Leaf = ""bad""
root.Name = nil
");

            AssertIndexerIs(typeof(MatrixGenericRoot), nameof(MatrixFieldRoot.IntValue), common: false);
            AssertIndexerIs(typeof(MatrixGenericRoot), nameof(MatrixFieldRoot.Leaf), common: false);

            Assert.Equal(7, root.IntValue);
            Assert.Same(originalLeaf, root.Leaf);
            Assert.Null(root.Name);

            lua.close(L);
        }

        // 1. FieldIndexer failure branches: common fallback path

        [Fact]
        public void CommonFieldIndexer_FailureBranches_AreRejected()
        {
            var L = NewState();
            var root = new MatrixCommonRoot();
            var originalLeaf = root.Leaf;

            ForceCommonIndexer(typeof(MatrixCommonRoot), nameof(MatrixFieldRoot.IntValue));
            ForceCommonIndexer(typeof(MatrixCommonRoot), nameof(MatrixFieldRoot.Leaf));
            ForceCommonIndexer(typeof(MatrixCommonRoot), nameof(MatrixFieldRoot.Name));

            SetGlobalObject(L, root, "root");
            SetGlobalObject(L, originalLeaf, "wrongLeaf");
            object wrongBoxed = 1.5;
            L.PushRef(new UnionRef<object>(ref wrongBoxed), LuaTypeHandler.Get(typeof(object)));
            L.setglobal(PCString.GetOrCreate("wrongBoxedCommon").CString);

            RunVoid(L, @"
root.IntValue = nil
root.IntValue = ""bad""
root.IntValue = wrongBoxedCommon
root.IntValue = wrongLeaf
root.Leaf = ""bad""
root.Name = nil
");

            AssertIndexerIs(typeof(MatrixCommonRoot), nameof(MatrixFieldRoot.IntValue), common: true);
            AssertIndexerIs(typeof(MatrixCommonRoot), nameof(MatrixFieldRoot.Leaf), common: true);

            Assert.Equal(7, root.IntValue);
            Assert.Same(originalLeaf, root.Leaf);
            Assert.Null(root.Name);

            lua.close(L);
        }

        // 2. GetLua<T>(out) bool matrix

        [Fact]
        public void GetLua_OutOverload_NilAndBaseInterfaceMatrix()
        {
            var L = NewState();

            L.pushnil();
            Assert.True(L.GetLua<object>(-1, out object? asObject));
            Assert.Null(asObject);
            Assert.True(L.GetLua<string>(-1, out string? asString));
            Assert.Null(asString);
            Assert.False(L.GetLua<int>(-1, out int asInt));
            Assert.Equal(0, asInt);
            L.pop(1);

            var derived = new MatrixDerivedBox { Value = 42 };
            L.PushObject(derived);
            Assert.True(L.GetLua<MatrixBaseBox>(-1, out MatrixBaseBox? asBase));
            Assert.Same(derived, asBase);
            Assert.True(L.GetLua<IMatrixBox>(-1, out IMatrixBox? asInterface));
            Assert.Same(derived, asInterface);
            Assert.False(L.GetLua<MatrixLeaf>(-1, out MatrixLeaf? asWrong));
            Assert.Null(asWrong);
            L.pop(1);

            L.PushUserData(derived, LuaTypeHandler.Get(typeof(object)));
            Assert.True(L.GetLua<MatrixBaseBox>(-1, out asBase));
            Assert.Same(derived, asBase);
            Assert.True(L.GetLua<MatrixDerivedBox>(-1, out MatrixDerivedBox? asDerived));
            Assert.Same(derived, asDerived);
            Assert.False(L.GetLua<string>(-1, out asString));
            Assert.Null(asString);
            L.pop(1);

            lua.close(L);
        }

        // 3. PushLua primitive matrix and boundaries

        [Fact]
        public void PushLua_AdditionalPrimitives_RoundTrip()
        {
            var L = NewState();

            AssertRoundTrip(L, (byte)200);
            AssertRoundTrip(L, (sbyte)-100);
            AssertRoundTrip(L, (short)-3000);
            AssertRoundTrip(L, (ushort)60000);
            AssertRoundTrip(L, 4000000000u);
            AssertRoundTrip(L, ulong.MaxValue);
            AssertRoundTrip(L, new UIntPtr(0x1234));
            AssertRoundTrip(L, 'A');

            L.PushLua(new CStringRef("csr"));
            Assert.Equal("csr", L.GetLua<string>(-1));
            L.pop(1);

            using (var cstring = new CString("cs"))
            {
                L.PushLua(cstring);
                Assert.Equal("cs", L.GetLua<string>(-1));
                L.pop(1);
            }

            L.PushLua(default(CStringRef));
            Assert.Equal(lua.TNIL, L.type(-1));
            L.pop(1);

            lua.close(L);
        }

        [Fact]
        public void GetLua_PrimitiveBoundaries_UseCurrentConversionRules()
        {
            var L = NewState();

            L.pushinteger(-1);
            Assert.Equal(uint.MaxValue, L.GetLua<uint>(-1));
            Assert.Equal(ulong.MaxValue, L.GetLua<ulong>(-1));
            Assert.Equal((char)0xffff, L.GetLua<char>(-1));
            L.pop(1);

            L.pushnumber(2.9);
            Assert.Equal(2, L.GetLua<int>(-1));
            Assert.Equal(2.9m, L.GetLua<decimal>(-1));
            L.pop(1);

            IntPtr p = new IntPtr(0x5678);
            L.pushlightuserdata(p);
            Assert.Equal(new UIntPtr(0x5678), L.GetLua<UIntPtr>(-1));
            Assert.Equal(p.ToInt64(), L.GetLua<object>(-1));
            L.pop(1);

            lua.close(L);
        }

        // 4. Adapter Resolve contract matrix

        [Fact]
        public void AdapterResolve_FromExtraObjvalIsObjAndDataSize_AreHonored()
        {
            var L = NewState();
            using var valueHandler = new MatrixTypeHandler(L, typeof(MatrixValue), "Matrix.Resolve.Value", true);
            using var objectHandler = new MatrixTypeHandler(L, typeof(MatrixLeaf), "Matrix.Resolve.Object", false);

            L.PushBlittable(new MatrixValue(11, 22), valueHandler);
            using (var fromAdapter = new MatrixAdapter(L, typeof(MatrixValue), "Matrix.Resolve.From", true) { UseFrom = true })
            {
                L.PushAdapter(-1, fromAdapter, new FieldOffset(0));
                var fromValue = L.GetUserData<MatrixValue>(-1);
                Assert.Equal(11, fromValue.A);
                Assert.Equal(22, fromValue.B);
                L.pop(1);
            }
            L.pop(1);

            using (var extraAdapter = new MatrixAdapter(L, null!, "Matrix.Resolve.Extra", true)
            {
                OverrideDataSize = UnsafeEx.RawSize<int>()
            })
            {
                L.PushBlittable(new MatrixValue(11, 22), valueHandler);
                L.PushAdapter(-1, extraAdapter, 5);
                Assert.Equal(5, L.GetUserData<int>(-1));
                L.pop(2);
            }

            var replacement = new MatrixLeaf(777);
            using (var objvalAdapter = new MatrixAdapter(L, typeof(MatrixLeaf), "Matrix.Resolve.Objval", false)
            {
                OverrideObjval = replacement
            })
            {
                L.PushUserData(new MatrixLeaf(1), objectHandler);
                L.PushAdapter(-1, objvalAdapter, 0);
                Assert.Same(replacement, L.GetUserData<MatrixLeaf>(-1));
                L.pop(2);
            }

            using (var isObjAdapter = new MatrixAdapter(L, typeof(MatrixLeaf), "Matrix.Resolve.IsObj", false)
            {
                OverrideObjval = new MatrixLeaf(888),
                OverrideIsObj = false,
                OverrideDataSize = IntPtr.Size
            })
            {
                L.PushUserData(new MatrixLeaf(2), objectHandler);
                L.PushAdapter(-1, isObjAdapter, 0);
                Assert.Null(L.GetUserData<MatrixLeaf>(-1));
                L.pop(2);
            }

            using (var dataSizeAdapter = new MatrixAdapter(L, null!, "Matrix.Resolve.DataSize", true)
            {
                OverrideDataSize = UnsafeEx.RawSize<int>() - 1
            })
            {
                L.PushBlittable(new MatrixValue(11, 22), valueHandler);
                L.PushAdapter(-1, dataSizeAdapter, 5);
                Assert.Equal(0, L.GetUserData<int>(-1));
                L.pop(2);
            }

            lua.close(L);
        }

        // 5. ObjectPool branches

        [Fact]
        public void PushObject_BaseHandler_DoesNotUseObjectPool()
        {
            var L = NewState();
            var obj = new MatrixDerivedBox { Value = 7 };
            var baseHandler = LuaTypeHandler.Get(typeof(object));

            L.PushObject(obj, baseHandler);
            IntPtr first = L.topointer(-1);
            L.PushObject(obj, baseHandler);
            IntPtr second = L.topointer(-1);

            Assert.NotEqual(first, second);
            Assert.Same(obj, L.GetLua<object>(-1));

            L.pop(2);
            lua.close(L);
        }

        [Fact]
        public void ObjectPool_LostWeakTableEntry_ClearsManagedCache()
        {
            var L = NewState();
            var obj = new MatrixDerivedBox { Value = 7 };
            var pool = LuaGlobalAttachment.Get(L).ObjectPool;

            L.PushObject(obj);
            IntPtr id = L.topointer(-1);

            pool.PushPoolTable(L);
            L.pushlightuserdata(id);
            L.pushnil();
            L.rawset(-3);
            L.pop(1);

            Assert.Equal(IntPtr.Zero, pool.TryPushPooled(L, obj));
            Assert.Null(pool.TryGet(id));

            L.pop(1);
            lua.close(L);
        }

        // 6. UnionRef GC handle lifecycle

        [Fact]
        public void TrackingUnionRef_CloseStateWithoutPop_DoesNotCrash()
        {
            var L = lua.newstate();
            using var handler = new MatrixTypeHandler(L, typeof(MatrixLeaf), "Matrix.UnionRef.Close", false);
            object target = new MatrixLeaf(123);

            L.PushRef(new UnionRef<object>(ref target), handler);
            lua.close(L);

            Assert.Equal(123, ((MatrixLeaf)target).Value);
        }

        [Fact]
        public void SameTrackingUnionRef_PushedTwice_ReadsBothAndSurvivesGc()
        {
            var L = lua.newstate();
            using var handler = new MatrixTypeHandler(L, typeof(MatrixLeaf), "Matrix.UnionRef.Twice", false);
            object target = new MatrixLeaf(456);
            var r = new UnionRef<object>(ref target);

            L.PushRef(r, handler);
            L.PushRef(r, handler);

            Assert.Equal(456, L.GetUserData<MatrixLeaf>(-1).Value);
            Assert.Equal(456, L.GetUserData<MatrixLeaf>(-2).Value);

            L.pop(2);
            L.gc(2);
            L.gc(2);

            Assert.Equal(456, ((MatrixLeaf)target).Value);
            lua.close(L);
        }

        // 7. Metatable creation branches

        [Fact]
        public void MetaNameNull_UsesAnonymousMetatableWithoutRegistryName()
        {
            var L = NewState();
            using var handler = new MatrixTypeHandler(L, typeof(MatrixLeaf), null, false);

            L.PushUserData(new MatrixLeaf(1), handler);

            Assert.True(L.getmetatable(-1));
            Assert.Equal(lua.TTABLE, L.type(-1));
            L.pop(1);

            L.getmetatable(new CStringSpan(typeof(MatrixLeaf).FullName!));
            Assert.Equal(lua.TNIL, L.type(-1));
            L.pop(1);

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void ExistingNamedMetatable_FillMetaTableOnlyOnce()
        {
            var L = NewState();
            using var handler = new MatrixTypeHandler(L, typeof(MatrixLeaf), "Matrix.Meta.Named", false);

            L.PushUserData(new MatrixLeaf(1), handler);
            L.PushUserData(new MatrixLeaf(2), handler);

            Assert.Equal(1, handler.FillCount);

            L.pop(2);
            lua.close(L);
        }

        [Fact]
        public void GcMetamethod_ExistsOnlyForObjectAndUnionRef()
        {
            var L = NewState();
            using var objectHandler = new MatrixTypeHandler(L, typeof(MatrixLeaf), "Matrix.Meta.Gc.Object", false);
            using var valueHandler = new MatrixTypeHandler(L, typeof(MatrixValue), "Matrix.Meta.Gc.Value", true);
            using var adapter = new MatrixAdapter(L, typeof(MatrixValue), "Matrix.Meta.Gc.Adapter", true);

            L.PushUserData(new MatrixLeaf(1), objectHandler);
            Assert.Equal(lua.TFUNCTION, RawMetaFieldType(L, -1, "__gc"));
            L.pop(1);

            object refObj = new MatrixLeaf(2);
            L.PushRef(new UnionRef<object>(ref refObj), objectHandler);
            Assert.Equal(lua.TFUNCTION, RawMetaFieldType(L, -1, "__gc"));
            L.pop(1);

            L.PushBlittable(new MatrixValue(1, 2), valueHandler);
            Assert.Equal(lua.TNIL, RawMetaFieldType(L, -1, "__gc"));
            L.pop(1);

            L.PushBlittable(new MatrixValue(3, 4), valueHandler);
            L.PushAdapter(-1, adapter);
            Assert.Equal(lua.TNIL, RawMetaFieldType(L, -1, "__gc"));
            L.pop(2);

            lua.close(L);
        }

        // 8. LuaTypeHandler cache and SelfHandled handle

        [Fact]
        public void LuaTypeHandler_Get_ReturnsCachedInstanceWithLiveHandle()
        {
            var first = LuaTypeHandler.Get(typeof(MatrixFieldRoot));
            var second = LuaTypeHandler.Get(typeof(MatrixFieldRoot));

            Assert.Same(first, second);
            Assert.NotEqual(IntPtr.Zero, first.R);
            Assert.Same(first, GCHandle.FromIntPtr(first.R).Target);
        }
    }
}
