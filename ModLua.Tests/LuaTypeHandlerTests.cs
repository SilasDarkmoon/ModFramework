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
    public class LuaTypeHandlerTests
    {
        public sealed class Leaf
        {
            public int Number;
            public string Text = string.Empty;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Nested
        {
            public int A;
            public float B;
        }

        public sealed class Root
        {
            public int IntValue;
            public float FloatValue;
            public string Name = string.Empty;
            public Leaf Leaf = new Leaf();
            public Nested Nested;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct InnerBlittable
        {
            public int A;
            public float B;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct OuterBlittable
        {
            public int Id;
            public double Value;
            public InnerBlittable Inner;
        }

        public sealed class DecimalRoot
        {
            public decimal Amount;
            public int Id;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DecimalBlittable
        {
            public int Id;
            public decimal Amount;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WithDecimal
        {
            public int Id;
            public decimal Amount;
            public string Name;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WithRef
        {
            public int Id;
            public string Name;
            public Leaf Leaf;

            public WithRef(int id, string name, Leaf leaf)
            {
                Id = id;
                Name = name;
                Leaf = leaf;
            }
        }

        public enum IntEnum
        {
            Zero = 0,
            One = 1,
            Seven = 7,
            Nine = 9,
        }

        public enum ByteEnum : byte
        {
            Zero = 0,
            One = 1,
            Max = 255,
        }

        public enum LongEnum : long
        {
            Zero = 0,
            Big = 1L << 40,
        }

        [Flags]
        public enum FlagsEnum : int
        {
            None = 0,
            A = 1,
            B = 2,
            C = 4,
        }

        public sealed class EnumRoot
        {
            public IntEnum State;
            public ByteEnum Small;
            public LongEnum Big;
            public FlagsEnum Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WithEnum
        {
            public int Id;
            public IntEnum State;
        }

        public sealed class GenericPathRoot
        {
            public int IntValue;
            public float FloatValue;
            public string Name = string.Empty;
            public Leaf Leaf = new Leaf();
            public Nested Nested;
            public decimal Amount;
            public IntEnum State;
        }

        public sealed class CommonFallbackRoot
        {
            public int IntValue;
            public float FloatValue;
            public string Name = string.Empty;
            public Leaf Leaf = new Leaf();
            public Nested Nested;
            public decimal Amount;
            public IntEnum State;
        }

        private static lua.State NewState()
        {
            var L = lua.newstate();
            L.openselectedlibs(-1, 0);
            return L;
        }

        private static void SetGlobalObject(lua.State L, object obj, string name)
        {
            L.PushObject(obj);
            L.setglobal(PCString.GetOrCreate(name).CString);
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

        private static int ForceCommonIndexer(Type ownerType, string fieldName)
        {
            var handler = LuaTypeHandler.Get(ownerType);
            var fi = ownerType.GetField(fieldName, BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(fi);

            lock (handler._IndexerList)
            {
                if (handler._IndexerMap.TryGetValue(fieldName, out int id))
                {
                    handler._IndexerList[id] = new LuaTypeHandler.IndexerInfo
                    {
                        Indexer = new LuaTypeHandler.FieldIndexerCommon(fi!),
                        Callable = null
                    };
                    return id;
                }

                id = handler._IndexerList.Count;
                handler._IndexerMap[fieldName] = id;
                handler._IndexerList.Add(new LuaTypeHandler.IndexerInfo
                {
                    Indexer = new LuaTypeHandler.FieldIndexerCommon(fi!),
                    Callable = null
                });
                return id;
            }
        }

        private static void AssertIndexerIsCommon(Type ownerType, string fieldName)
        {
            var handler = LuaTypeHandler.Get(ownerType);
            int id = handler._IndexerMap[fieldName];
            Assert.IsType<LuaTypeHandler.FieldIndexerCommon>(handler._IndexerList[id].Indexer);
        }

        private static void AssertIndexerIsGeneric(Type ownerType, string fieldName)
        {
            var handler = LuaTypeHandler.Get(ownerType);
            int id = handler._IndexerMap[fieldName];
            Type indexerType = handler._IndexerList[id].Indexer!.GetType();
            Assert.True(indexerType.IsGenericType);
            Assert.Equal(typeof(LuaTypeHandler.FieldIndexer<>), indexerType.GetGenericTypeDefinition());
        }

        [Fact]
        public void PushObject_MultiLevelFields_BlittableAndNonBlittable()
        {
            var L = NewState();
            var root = new Root
            {
                IntValue = 1,
                FloatValue = 1.5f,
                Name = "before",
                Leaf = new Leaf { Number = 2, Text = "leaf-before" },
                Nested = new Nested { A = 3, B = 4.5f }
            };

            SetGlobalObject(L, root, "root");

            RunVoid(L, @"
root.IntValue = 11
root.FloatValue = 22.5
root.Name = ""hello""
root.Leaf.Number = 42
root.Leaf.Text = ""leaf-after""
root.Nested.A = 77
root.Nested.B = 88.5
");

            Assert.Equal(11, root.IntValue);
            Assert.Equal(22.5f, root.FloatValue);
            Assert.Equal("hello", root.Name);
            Assert.Equal(42, root.Leaf.Number);
            Assert.Equal("leaf-after", root.Leaf.Text);
            Assert.Equal(77, root.Nested.A);
            Assert.Equal(88.5f, root.Nested.B);

            Assert.Equal(11, RunValue<int>(L, "return root.IntValue"));
            Assert.Equal(22.5f, RunValue<float>(L, "return root.FloatValue"));
            Assert.Equal("hello", RunValue<string>(L, "return root.Name"));
            Assert.Equal(42, RunValue<int>(L, "return root.Leaf.Number"));
            Assert.Equal("leaf-after", RunValue<string>(L, "return root.Leaf.Text"));
            Assert.Equal(77, RunValue<int>(L, "return root.Nested.A"));
            Assert.Equal(88.5f, RunValue<float>(L, "return root.Nested.B"));

            lua.close(L);
        }

        [Fact]
        public void FieldIndexerGeneric_ValueTypeMismatchIsRejected()
        {
            var L = NewState();
            var root = new Root { IntValue = 7, FloatValue = 1.5f };

            SetGlobalObject(L, root, "root");
            RunVoid(L, "root.IntValue = \"bad\"");

            Assert.Equal(7, root.IntValue);
            Assert.Equal(7, RunValue<int>(L, "return root.IntValue"));

            lua.close(L);
        }

        [Fact]
        public void FieldIndexerGeneric_ReferenceTypeMismatchIsRejected()
        {
            var L = NewState();
            var root = new Root { Leaf = new Leaf { Number = 9 } };
            var originalLeaf = root.Leaf;

            SetGlobalObject(L, root, "root");
            RunVoid(L, "root.Leaf = \"bad\"");

            Assert.Same(originalLeaf, root.Leaf);

            lua.close(L);
        }

        [Fact]
        public void FieldIndexerCommon_NullReferenceAssignmentIsAllowed()
        {
            var L = NewState();
            var root = new Root { Name = "before" };

            SetGlobalObject(L, root, "root");
            RunVoid(L, "root.Name = nil");

            Assert.Null(root.Name);

            lua.close(L);
        }

        [Fact]
        public void FieldIndexerCommon_ValueTypeFieldRejectsObjectOfDifferentType()
        {
            var L = NewState();
            var root = new Root();
            var leaf = new Leaf { Number = 123 };

            SetGlobalObject(L, root, "root");
            SetGlobalObject(L, leaf, "leaf");
            RunVoid(L, "root.Nested = leaf");

            Assert.Equal(default, root.Nested);

            lua.close(L);
        }

        [Fact]
        public void NonBlittableStruct_GenericPush_IsBoxedObject_AndFieldsRoundTrip()
        {
            var L = NewState();
            var value = new WithRef(1, "before", new Leaf { Number = 2, Text = "leaf-before" });

            Assert.False(UnsafeEx.IsBlittable<WithRef>());
            Assert.False(LuaTypeHandler.Get(typeof(WithRef)).IsBlittable ?? true);

            L.PushUserData(value);
            Assert.Equal(LuaUserDataFlags.Object, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);
            Assert.Equal(typeof(WithRef), L.GetUserDataType(-1));
            L.setglobal(PCString.GetOrCreate("s").CString);

            RunVoid(L, @"
s.Id = 11
s.Name = ""after""
s.Leaf.Number = 42
s.Leaf.Text = ""leaf-after""
");

            L.getglobal(PCString.GetOrCreate("s").CString);
            var boxed = L.GetUserData<WithRef>(-1);
            L.pop(1);

            Assert.Equal(11, boxed.Id);
            Assert.Equal("after", boxed.Name);
            Assert.Equal(42, boxed.Leaf.Number);
            Assert.Equal("leaf-after", boxed.Leaf.Text);

            Assert.Equal(1, value.Id);
            Assert.Equal("before", value.Name);
            Assert.Equal(42, value.Leaf.Number);
            Assert.Equal("leaf-after", value.Leaf.Text);

            Assert.Equal(11, RunValue<int>(L, "return s.Id"));
            Assert.Equal("after", RunValue<string>(L, "return s.Name"));
            Assert.Equal(42, RunValue<int>(L, "return s.Leaf.Number"));
            Assert.Equal("leaf-after", RunValue<string>(L, "return s.Leaf.Text"));

            lua.close(L);
        }

        [Fact]
        public void NonBlittableStruct_GetUserDataRef_MutatesBoxedCopyOnly()
        {
            var L = NewState();
            var value = new WithRef(1, "before", new Leaf { Number = 2, Text = "leaf" });
            object boxed = value;

            L.PushObject(boxed);
            Assert.Equal(LuaUserDataFlags.Object, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);

            ref var r = ref L.GetUserDataRef<WithRef>(-1, out var refValue);
            r.Id = 99;
            r.Name = "box";

            Assert.Equal(1, refValue.Id);
            Assert.Equal("before", refValue.Name);
            Assert.Equal(99, ((WithRef)boxed).Id);
            Assert.Equal("box", ((WithRef)boxed).Name);
            Assert.Equal(1, value.Id);
            Assert.Equal("before", value.Name);

            L.pop(1);
            lua.close(L);
        }

        [Fact]
        public void NonBlittableStruct_SameBoxedObject_UsesObjectPool()
        {
            var L = NewState();
            object boxed = new WithRef(1, "before", new Leaf { Number = 2, Text = "leaf" });

            L.PushObject(boxed);
            IntPtr first = L.topointer(-1);
            L.PushObject(boxed);
            IntPtr second = L.topointer(-1);

            Assert.Equal(first, second);
            Assert.Same(boxed, L.GetUserData<object>(-1));

            L.pop(2);
            lua.close(L);
        }

        [Fact]
        public void FieldIndexerCommon_DecimalField_ReadWrite()
        {
            var L = NewState();
            var root = new DecimalRoot { Amount = 1.5m, Id = 7 };

            SetGlobalObject(L, root, "d");

            Assert.Equal(1.5m, RunValue<decimal>(L, "return d.Amount"));

            RunVoid(L, "d.Amount = 123.45");
            Assert.Equal(123.45m, root.Amount);
            Assert.Equal(123.45m, RunValue<decimal>(L, "return d.Amount"));

            RunVoid(L, "d.Amount = 7");
            Assert.Equal(7m, root.Amount);

            RunVoid(L, "d.Amount = true");
            Assert.Equal(1m, root.Amount);

            lua.close(L);
        }

        [Fact]
        public void FieldIndexerGeneric_DecimalField_TypeMismatchIsRejected()
        {
            var L = NewState();
            var root = new DecimalRoot { Amount = 9.25m };

            SetGlobalObject(L, root, "d");
            RunVoid(L, "d.Amount = \"bad\"");

            Assert.Equal(9.25m, root.Amount);
            Assert.Equal(9.25m, RunValue<decimal>(L, "return d.Amount"));

            lua.close(L);
        }

        [Fact]
        public void FieldIndexerCommon_DecimalField_InBlittableStruct()
        {
            var L = NewState();
            var value = new DecimalBlittable { Id = 1, Amount = 2.5m };

            Assert.True(UnsafeEx.IsBlittable<DecimalBlittable>());

            L.PushUserData(value);
            Assert.Equal(LuaUserDataFlags.ValueType, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);
            L.setglobal(PCString.GetOrCreate("s").CString);

            RunVoid(L, @"
s.Id = 11
s.Amount = 99.75
");

            Assert.Equal(99.75m, RunValue<decimal>(L, "return s.Amount"));
            Assert.Equal(11, RunValue<int>(L, "return s.Id"));

            L.getglobal(PCString.GetOrCreate("s").CString);
            var updated = L.GetUserData<DecimalBlittable>(-1);
            L.pop(1);

            Assert.Equal(11, updated.Id);
            Assert.Equal(99.75m, updated.Amount);
            Assert.Equal(1, value.Id);
            Assert.Equal(2.5m, value.Amount);

            lua.close(L);
        }

        [Fact]
        public void FieldIndexerCommon_DecimalField_InNonBlittableStruct()
        {
            var L = NewState();
            var value = new WithDecimal { Id = 1, Amount = 2.5m, Name = "n" };

            Assert.False(UnsafeEx.IsBlittable<WithDecimal>());

            L.PushUserData(value);
            Assert.Equal(LuaUserDataFlags.Object, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);
            L.setglobal(PCString.GetOrCreate("s").CString);

            RunVoid(L, @"
s.Id = 11
s.Amount = 99.75
s.Name = ""after""
");

            L.getglobal(PCString.GetOrCreate("s").CString);
            var boxed = L.GetUserData<WithDecimal>(-1);
            L.pop(1);

            Assert.Equal(11, boxed.Id);
            Assert.Equal(99.75m, boxed.Amount);
            Assert.Equal("after", boxed.Name);

            Assert.Equal(1, value.Id);
            Assert.Equal(2.5m, value.Amount);
            Assert.Equal("n", value.Name);

            Assert.Equal(99.75m, RunValue<decimal>(L, "return s.Amount"));

            lua.close(L);
        }

        [Fact]
        public void FieldIndexerCommon_EnumFields_ReadWrite()
        {
            var L = NewState();
            var root = new EnumRoot
            {
                State = IntEnum.One,
                Small = ByteEnum.One,
                Big = LongEnum.Zero,
                Flags = FlagsEnum.None,
            };

            SetGlobalObject(L, root, "e");

            Assert.Equal(IntEnum.One, RunValue<IntEnum>(L, "return e.State"));
            Assert.Equal(ByteEnum.One, RunValue<ByteEnum>(L, "return e.Small"));

            RunVoid(L, @"
e.State = 7
e.Small = 255
e.Big = 1099511627776
e.Flags = 7
");

            Assert.Equal(IntEnum.Seven, root.State);
            Assert.Equal(ByteEnum.Max, root.Small);
            Assert.Equal(LongEnum.Big, root.Big);
            Assert.Equal(FlagsEnum.A | FlagsEnum.B | FlagsEnum.C, root.Flags);

            Assert.Equal(IntEnum.Seven, RunValue<IntEnum>(L, "return e.State"));
            Assert.Equal(ByteEnum.Max, RunValue<ByteEnum>(L, "return e.Small"));
            Assert.Equal(LongEnum.Big, RunValue<LongEnum>(L, "return e.Big"));
            Assert.Equal(FlagsEnum.A | FlagsEnum.B | FlagsEnum.C, RunValue<FlagsEnum>(L, "return e.Flags"));

            lua.close(L);
        }

        [Fact]
        public void FieldIndexerCommon_EnumField_ConvertsNumbersAndBool()
        {
            var L = NewState();
            var root = new EnumRoot();

            SetGlobalObject(L, root, "e");

            RunVoid(L, "e.State = 2.9");
            Assert.Equal((IntEnum)2, root.State);

            RunVoid(L, "e.State = true");
            Assert.Equal((IntEnum)1, root.State);

            RunVoid(L, "e.State = false");
            Assert.Equal(IntEnum.Zero, root.State);

            lua.close(L);
        }

        [Fact]
        public void FieldIndexerGeneric_EnumField_TypeMismatchIsRejected()
        {
            var L = NewState();
            var root = new EnumRoot { State = IntEnum.Seven };

            SetGlobalObject(L, root, "e");
            RunVoid(L, "e.State = \"bad\"");

            Assert.Equal(IntEnum.Seven, root.State);
            Assert.Equal(IntEnum.Seven, RunValue<IntEnum>(L, "return e.State"));

            lua.close(L);
        }

        [Fact]
        public void FieldIndexerCommon_EnumField_AcceptsExactEnumUserdata()
        {
            var L = NewState();
            var root = new EnumRoot();

            SetGlobalObject(L, root, "e");
            L.PushObject(IntEnum.Nine);
            L.setglobal(PCString.GetOrCreate("nine").CString);

            RunVoid(L, "e.State = nine");
            Assert.Equal(IntEnum.Nine, root.State);

            lua.close(L);
        }

        [Fact]
        public void FieldIndexerCommon_EnumField_InBlittableStruct()
        {
            var L = NewState();
            var value = new WithEnum { Id = 1, State = IntEnum.One };

            Assert.True(UnsafeEx.IsBlittable<WithEnum>());

            L.PushUserData(value);
            Assert.Equal(LuaUserDataFlags.ValueType, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);
            L.setglobal(PCString.GetOrCreate("s").CString);

            RunVoid(L, @"
s.Id = 11
s.State = 9
");

            L.getglobal(PCString.GetOrCreate("s").CString);
            var updated = L.GetUserData<WithEnum>(-1);
            L.pop(1);

            Assert.Equal(11, updated.Id);
            Assert.Equal(IntEnum.Nine, updated.State);
            Assert.Equal(1, value.Id);
            Assert.Equal(IntEnum.One, value.State);

            Assert.Equal(IntEnum.Nine, RunValue<IntEnum>(L, "return s.State"));

            lua.close(L);
        }

        [Fact]
        public void UnionRefObject_AdapterParent_FieldRoundTrip()
        {
            var L = NewState();
            var root = new Root
            {
                IntValue = 1,
                Name = "before",
                Leaf = new Leaf { Number = 2, Text = "leaf-before" },
                Nested = new Nested { A = 3, B = 4.5f }
            };
            object rootObj = root;

            L.PushRef(new UnionRef<object>(ref rootObj), LuaTypeHandler.Get(typeof(Root)));
            L.setglobal(PCString.GetOrCreate("u").CString);

            L.getglobal(PCString.GetOrCreate("u").CString);
            L.PushAdapter(-1, LuaTypeHandler.Get(typeof(Root)));
            L.setglobal(PCString.GetOrCreate("ad").CString);

            RunVoid(L, @"
ad.IntValue = 11
ad.Name = ""after""
ad.Leaf.Number = 42
ad.Nested.A = 77
");

            Assert.Equal(11, root.IntValue);
            Assert.Equal("after", root.Name);
            Assert.Equal(42, root.Leaf.Number);
            Assert.Equal(77, root.Nested.A);

            Assert.Equal(11, RunValue<int>(L, "return ad.IntValue"));
            Assert.Equal("after", RunValue<string>(L, "return ad.Name"));
            Assert.Equal(77, RunValue<int>(L, "return ad.Nested.A"));

            lua.close(L);
        }

        [Fact]
        public void GenericFieldIndexer_MultiLevel_RoundTrip()
        {
            var L = NewState();
            var root = new GenericPathRoot
            {
                IntValue = 1,
                FloatValue = 1.5f,
                Name = "before",
                Leaf = new Leaf { Number = 2, Text = "leaf-before" },
                Nested = new Nested { A = 3, B = 4.5f },
                Amount = 9.25m,
                State = IntEnum.One
            };

            SetGlobalObject(L, root, "root");

            RunVoid(L, @"
root.IntValue = 11
root.FloatValue = 22.5
root.Name = ""hello""
root.Leaf.Number = 42
root.Leaf.Text = ""leaf-after""
root.Nested.A = 77
root.Nested.B = 88.5
root.Amount = 123.5
root.State = 7
");

            AssertIndexerIsGeneric(typeof(GenericPathRoot), nameof(GenericPathRoot.IntValue));
            AssertIndexerIsGeneric(typeof(GenericPathRoot), nameof(GenericPathRoot.Nested));

            Assert.Equal(11, root.IntValue);
            Assert.Equal(22.5f, root.FloatValue);
            Assert.Equal("hello", root.Name);
            Assert.Equal(42, root.Leaf.Number);
            Assert.Equal("leaf-after", root.Leaf.Text);
            Assert.Equal(77, root.Nested.A);
            Assert.Equal(88.5f, root.Nested.B);
            Assert.Equal(123.5m, root.Amount);
            Assert.Equal(IntEnum.Seven, root.State);

            Assert.Equal(11, RunValue<int>(L, "return root.IntValue"));
            Assert.Equal("hello", RunValue<string>(L, "return root.Name"));

            Assert.Equal(77, RunValue<int>(L, "return root.Nested.A"));
            Assert.Equal(123.5m, RunValue<decimal>(L, "return root.Amount"));
            Assert.Equal(IntEnum.Seven, RunValue<IntEnum>(L, "return root.State"));

            lua.close(L);
        }

        [Fact]
        public void CommonFallback_FieldIndexerCommon_RoundTrip()
        {
            var L = NewState();
            var root = new CommonFallbackRoot
            {
                IntValue = 1,
                FloatValue = 1.5f,
                Name = "before",
                Leaf = new Leaf { Number = 2, Text = "leaf-before" },
                Nested = new Nested { A = 3, B = 4.5f },
                Amount = 9.25m,
                State = IntEnum.One
            };

            ForceCommonIndexer(typeof(CommonFallbackRoot), nameof(CommonFallbackRoot.IntValue));
            ForceCommonIndexer(typeof(CommonFallbackRoot), nameof(CommonFallbackRoot.FloatValue));
            ForceCommonIndexer(typeof(CommonFallbackRoot), nameof(CommonFallbackRoot.Name));
            ForceCommonIndexer(typeof(CommonFallbackRoot), nameof(CommonFallbackRoot.Leaf));
            ForceCommonIndexer(typeof(CommonFallbackRoot), nameof(CommonFallbackRoot.Nested));
            ForceCommonIndexer(typeof(CommonFallbackRoot), nameof(CommonFallbackRoot.Amount));
            ForceCommonIndexer(typeof(CommonFallbackRoot), nameof(CommonFallbackRoot.State));

            AssertIndexerIsCommon(typeof(CommonFallbackRoot), nameof(CommonFallbackRoot.IntValue));
            AssertIndexerIsCommon(typeof(CommonFallbackRoot), nameof(CommonFallbackRoot.Nested));

            SetGlobalObject(L, root, "root");

            RunVoid(L, @"
root.IntValue = 11
root.FloatValue = 22.5
root.Name = ""hello""
root.Leaf.Number = 42
root.Leaf.Text = ""leaf-after""
root.Nested.A = 77
root.Nested.B = 88.5
root.Amount = 123.5
root.State = 7
");

            Assert.Equal(11, root.IntValue);
            Assert.Equal(22.5f, root.FloatValue);
            Assert.Equal("hello", root.Name);
            Assert.Equal(42, root.Leaf.Number);
            Assert.Equal("leaf-after", root.Leaf.Text);
            Assert.Equal(77, root.Nested.A);
            Assert.Equal(88.5f, root.Nested.B);
            Assert.Equal(123.5m, root.Amount);
            Assert.Equal(IntEnum.Seven, root.State);

            Assert.Equal(11, RunValue<int>(L, "return root.IntValue"));
            Assert.Equal("hello", RunValue<string>(L, "return root.Name"));
            Assert.Equal(77, RunValue<int>(L, "return root.Nested.A"));
            Assert.Equal(123.5m, RunValue<decimal>(L, "return root.Amount"));
            Assert.Equal(IntEnum.Seven, RunValue<IntEnum>(L, "return root.State"));

            lua.close(L);
        }

        [Fact]
        public void GenericFieldIndexer_UnionRefObject_BoxedValue_ToValueField()
        {
            var L = NewState();
            var root = new GenericPathRoot();

            SetGlobalObject(L, root, "root");

            object boxed = 123;
            L.PushRef(new UnionRef<object>(ref boxed), LuaTypeHandler.Get(typeof(object)));
            L.setglobal(PCString.GetOrCreate("boxed").CString);

            RunVoid(L, "root.IntValue = boxed");

            AssertIndexerIsGeneric(typeof(GenericPathRoot), nameof(GenericPathRoot.IntValue));
            Assert.Equal(123, root.IntValue);
            Assert.Equal(123, RunValue<int>(L, "return root.IntValue"));

            lua.close(L);
        }

        [Fact]
        public void CommonFallback_UnionRefObject_BoxedValue_ToValueField()
        {
            var L = NewState();
            var root = new CommonFallbackRoot();

            ForceCommonIndexer(typeof(CommonFallbackRoot), nameof(CommonFallbackRoot.IntValue));
            SetGlobalObject(L, root, "root");

            object boxed = 123;
            L.PushRef(new UnionRef<object>(ref boxed), LuaTypeHandler.Get(typeof(object)));
            L.setglobal(PCString.GetOrCreate("boxed").CString);

            RunVoid(L, "root.IntValue = boxed");

            Assert.Equal(123, root.IntValue);
            Assert.Equal(123, RunValue<int>(L, "return root.IntValue"));

            lua.close(L);
        }

        [Fact]
        public void PushBlittable_MultiLevelFields_RoundTrip()
        {
            var L = NewState();
            var value = new OuterBlittable
            {
                Id = 1,
                Value = 2.5,
                Inner = new InnerBlittable { A = 3, B = 4.5f }
            };

            var handler = LuaTypeHandler.Get(typeof(OuterBlittable));
            L.PushBlittable(value, handler);
            L.setglobal(PCString.GetOrCreate("v").CString);

            RunVoid(L, @"
v.Id = 100
v.Value = 200.5
v.Inner.A = 300
v.Inner.B = 400.5
");

            var updated = RunValue<OuterBlittable>(L, "return v");
            Assert.Equal(100, updated.Id);
            Assert.Equal(200.5, updated.Value);
            Assert.Equal(300, updated.Inner.A);
            Assert.Equal(400.5f, updated.Inner.B);

            Assert.Equal(100, RunValue<int>(L, "return v.Id"));
            Assert.Equal(200.5, RunValue<double>(L, "return v.Value"));
            Assert.Equal(300, RunValue<int>(L, "return v.Inner.A"));
            Assert.Equal(400.5f, RunValue<float>(L, "return v.Inner.B"));

            Assert.Equal(1, value.Id);
            Assert.Equal(2.5, value.Value);
            Assert.Equal(3, value.Inner.A);
            Assert.Equal(4.5f, value.Inner.B);

            lua.close(L);
        }
    }
}
