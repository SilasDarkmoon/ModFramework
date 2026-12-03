using System;
using System.Runtime.InteropServices;
using Mod;
using Mod.LowLevel;
using Mod.Lua;
using Xunit;
using lua = Mod.Lua.LuaLib;

namespace Mod.Lua.Tests
{
    public class LuaAdapterChainProbeTests
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct ProbeValue
        {
            public int A;
            public int B;
            public ProbeValue(int a, int b) { A = a; B = b; }
        }

        private sealed class ProbeValueHandler : ILuaTypeHandler, IDisposable
        {
            private GCHandle _Handle;
            public lua.State L { get; }
            public Type T => typeof(ProbeValue);
            public PCString MetaName { get; }
            public bool? IsBlittable => true;
            public bool IsMetaComplete => false;
            public IntPtr R => GCHandle.ToIntPtr(_Handle);

            public ProbeValueHandler(lua.State l)
            {
                L = l;
                MetaName = PCString.GetOrCreate("LuaAdapterChainProbe.Value");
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

        private sealed class CountingAdapter : ILuaTypeAdapter, IDisposable
        {
            private GCHandle _Handle;
            public lua.State L { get; }
            public Type T => typeof(ProbeValue);
            public PCString MetaName { get; }
            public bool? IsBlittable => true;
            public bool IsMetaComplete => false;
            public bool ShouldInheritExtraFields => false;
            public IntPtr R => GCHandle.ToIntPtr(_Handle);

            public int CalculateExCount { get; private set; }
            public int MaxCalculateExCalls { get; set; } = 3;
            public bool NullExType { get; set; }
            public int LastResultEx { get; private set; }
            public int LastSelfEx { get; private set; }

            public CountingAdapter(lua.State l)
            {
                L = l;
                MetaName = PCString.GetOrCreate("LuaAdapterChainProbe.CountingAdapter");
                _Handle = GCHandle.Alloc(this);
            }

            public void FillMetaTable(lua.State l) { }

            public ref byte Resolve(ref byte from, ref object objval, ref bool isobj, ref int dataSize, in byte ex)
            {
                return ref Ref.Unprotect(in ex);
            }

            public Type AdapterExType => NullExType ? null! : typeof(FieldOffset);

            public bool CalculateEx(Type typeEx, ref byte resultEx, in byte selfEx)
            {
                CalculateExCount++;
                if (CalculateExCount > MaxCalculateExCalls)
                {
                    return false;
                }

                if (typeEx != typeof(FieldOffset)) return false;

                int result = Ref.ConvertRef<byte, int>(ref resultEx);
                int self = Ref.ConvertRef<byte, int>(ref Ref.Unprotect(in selfEx));
                LastResultEx = result;
                LastSelfEx = self;
                result += self;
                Ref.ConvertRef<byte, int>(ref resultEx) = result;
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
        public void PushAdapterParent_RelativeIndex_ReturnsRootAndAccumulatesEx()
        {
            RunPushAdapterParentProbe(useAbsoluteIndex: false);
        }

        [Fact]
        public void PushAdapterParent_AbsoluteIndex_ReturnsRootAndAccumulatesEx()
        {
            RunPushAdapterParentProbe(useAbsoluteIndex: true);
        }

        [Fact]
        public void PushAdapterParent_TwoAdapters_AccumulatesBothOffsets()
        {
            var L = lua.newstate();
            using var valueHandler = new ProbeValueHandler(L);
            using var adapter = new CountingAdapter(L);

            L.PushBlittable(new ProbeValue(7, 8), valueHandler);
            L.PushAdapter(-1, adapter, new FieldOffset(10));
            L.PushAdapter(-1, adapter, new FieldOffset(20));

            int stackBefore = L.gettop();
            int finalOffset = 0;
            L.PushAdapterParent(-1, ref Ref.ConvertRef<int, byte>(ref finalOffset));
            int stackAfter = L.gettop();

            LuaUserDataFlags topKind = L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind;

            Assert.Equal(stackBefore + 1, stackAfter);
            Assert.Equal(2, adapter.CalculateExCount);
            Assert.Equal(30, finalOffset);
            Assert.Equal(20, adapter.LastResultEx);
            Assert.Equal(10, adapter.LastSelfEx);
            Assert.Equal(LuaUserDataFlags.ValueType, topKind);

            L.pop(L.gettop());
            lua.close(L);
        }

        [Fact]
        public void PushAdapterParent_SlimAdapter_StopsAtParent()
        {
            var L = lua.newstate();
            using var valueHandler = new ProbeValueHandler(L);
            using var adapter = new CountingAdapter(L);

            L.PushBlittable(new ProbeValue(7, 8), valueHandler);
            L.PushAdapter(-1, adapter);

            int stackBefore = L.gettop();
            int finalOffset = 0;
            L.PushAdapterParent(-1, ref Ref.ConvertRef<int, byte>(ref finalOffset));
            int stackAfter = L.gettop();

            Assert.Equal(stackBefore + 1, stackAfter);
            Assert.Equal(0, adapter.CalculateExCount);
            Assert.Equal(0, finalOffset);
            Assert.Equal(LuaUserDataFlags.ValueType, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);

            L.pop(L.gettop());
            lua.close(L);
        }

        [Fact]
        public void PushAdapterParent_NullAdapterExType_StopsAtParent()
        {
            var L = lua.newstate();
            using var valueHandler = new ProbeValueHandler(L);
            using var adapter = new CountingAdapter(L) { NullExType = true };

            L.PushBlittable(new ProbeValue(7, 8), valueHandler);
            L.PushAdapter(-1, adapter, new FieldOffset(11));

            int stackBefore = L.gettop();
            int finalOffset = 0;
            L.PushAdapterParent(-1, ref Ref.ConvertRef<int, byte>(ref finalOffset));
            int stackAfter = L.gettop();

            Assert.Equal(stackBefore + 1, stackAfter);
            Assert.Equal(0, adapter.CalculateExCount);
            Assert.Equal(0, finalOffset);
            Assert.Equal(LuaUserDataFlags.ValueType, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);

            L.pop(L.gettop());
            lua.close(L);
        }

        [Fact]
        public void PushAdapterParent_CalculateExFalse_StopsAtCurrentAdapter()
        {
            var L = lua.newstate();
            using var valueHandler = new ProbeValueHandler(L);
            using var adapter = new CountingAdapter(L) { MaxCalculateExCalls = 0 };

            L.PushBlittable(new ProbeValue(7, 8), valueHandler);
            L.PushAdapter(-1, adapter, new FieldOffset(11));

            int stackBefore = L.gettop();
            int finalOffset = 0;
            L.PushAdapterParent(-1, ref Ref.ConvertRef<int, byte>(ref finalOffset));
            int stackAfter = L.gettop();

            Assert.Equal(stackBefore + 1, stackAfter);
            Assert.Equal(1, adapter.CalculateExCount);
            Assert.Equal(0, finalOffset);
            Assert.Equal(LuaUserDataFlags.Adapter, L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind);

            L.pop(L.gettop());
            lua.close(L);
        }

        [Fact]
        public void PushAdapterParent_NonUserdataParent_StopsAtPrimitive()
        {
            var L = lua.newstate();
            using var adapter = new CountingAdapter(L);

            L.pushinteger(123);
            L.PushAdapter(-1, adapter, new FieldOffset(11));

            int stackBefore = L.gettop();
            int finalOffset = 0;
            L.PushAdapterParent(-1, ref Ref.ConvertRef<int, byte>(ref finalOffset));
            int stackAfter = L.gettop();

            Assert.Equal(stackBefore + 1, stackAfter);
            Assert.Equal(1, adapter.CalculateExCount);
            Assert.Equal(11, finalOffset);
            Assert.Equal(lua.TNUMBER, L.type(-1));

            L.pop(L.gettop());
            lua.close(L);
        }

        private static void RunPushAdapterParentProbe(bool useAbsoluteIndex)
        {
            var L = lua.newstate();
            using var valueHandler = new ProbeValueHandler(L);
            using var adapter = new CountingAdapter(L);

            L.PushBlittable(new ProbeValue(7, 8), valueHandler);
            L.PushAdapter(-1, adapter, new FieldOffset(11));

            int adapterIndex = useAbsoluteIndex ? L.gettop() : -1;
            int stackBefore = L.gettop();
            int finalOffset = 0;
            L.PushAdapterParent(adapterIndex, ref Ref.ConvertRef<int, byte>(ref finalOffset));
            int stackAfter = L.gettop();

            LuaUserDataFlags topKind = L.GetUserDataHeader(-1).Flags & LuaUserDataFlags.UserDataKind;

            Assert.Equal(stackBefore + 1, stackAfter);
            Assert.Equal(1, adapter.CalculateExCount);
            Assert.Equal(11, finalOffset);
            Assert.Equal(0, adapter.LastResultEx);
            Assert.Equal(11, adapter.LastSelfEx);
            Assert.Equal(LuaUserDataFlags.ValueType, topKind);

            L.pop(L.gettop());
            lua.close(L);
        }
    }
}
