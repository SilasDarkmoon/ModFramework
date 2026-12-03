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
    public class UnionRefGcLifecycleTests
    {
        private sealed class RefHandler : ILuaTypeHandler, IDisposable
        {
            private GCHandle _Handle;
            public lua.State L { get; }
            public Type T { get; }
            public PCString MetaName { get; }
            public bool? IsBlittable => true;
            public bool IsMetaComplete => false;
            public IntPtr R => GCHandle.ToIntPtr(_Handle);

            public RefHandler(lua.State l, Type t, string metaName)
            {
                L = l;
                T = t;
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

        private sealed class RefTarget
        {
            public int Value;
            public RefTarget(int value) { Value = value; }
        }

        [Fact]
        public void TrackingUnionRef_GcReleasesTrackedHandle()
        {
            var L = lua.newstate();
            using var handler = new RefHandler(L, typeof(RefTarget), "UnionRefGcLifecycle.Tracking");

            WeakReference weak = PushTrackingUnionRefAndDrop(L, handler);

            L.gc(2);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.False(weak.IsAlive);

            lua.close(L);
        }

        [Fact]
        public void TrackingUnionRef_DoubleGc_DoesNotCrash()
        {
            var L = lua.newstate();
            using var handler = new RefHandler(L, typeof(RefTarget), "UnionRefGcLifecycle.DoubleGc");

            object target = new RefTarget(123);
            L.PushRef(new UnionRef<object>(ref target), handler);
            L.pop(1);

            L.gc(2);
            L.gc(2);

            Assert.Equal(123, ((RefTarget)target).Value);

            lua.close(L);
        }

        [Fact]
        public void RawUnionRef_GcDoesNotInvalidateSourceVariable()
        {
            var L = lua.newstate();
            using var handler = new RefHandler(L, typeof(RefTarget), "UnionRefGcLifecycle.Raw");

            object target = new RefTarget(456);
            var rawRef = new UnionRef<object>(UnionRef.RefType.Raw);
            rawRef.SetRef(ref target);
            Assert.Equal(UnionRef.RefType.Raw, rawRef.Type);

            L.PushRef(rawRef, handler);
            L.pop(1);

            L.gc(2);
            L.gc(2);

            Assert.Equal(456, ((RefTarget)target).Value);

            lua.close(L);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference PushTrackingUnionRefAndDrop(lua.State L, ILuaTypeHandler handler)
        {
            object target = new RefTarget(999);
            var weak = new WeakReference(target);

            L.PushRef(new UnionRef<object>(ref target), handler);
            L.pop(1);

            return weak;
        }
    }
}
