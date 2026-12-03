using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Mod;
using Mod.LowLevel;
using Mod.Lua;
using Xunit;
using lua = Mod.Lua.LuaLib;

namespace Mod.Lua.Tests
{
    public class LuaExporterMetaTests
    {
        private sealed class ProbeObject
        {
            public int Value;
            public string Name = string.Empty;
            public int LastIndex;
            public int IndexValue;
        }

        private sealed class ProbeHandler : ILuaTypeAdapter, IDisposable
        {
            private GCHandle _Handle;

            public lua.State L { get; }
            public Type T { get; }
            public PCString MetaName { get; }
            public bool? IsBlittable => false;
            public bool IsMetaComplete { get; set; }
            public Type InnerType => T;
            public bool ShouldInheritExtraFields { get; set; }
            public IntPtr R => GCHandle.ToIntPtr(_Handle);

            public ProbeObject Target { get; }
            public Dictionary<string, int> SearchCounts { get; } = new Dictionary<string, int>();
            public Dictionary<int, int> CallIndexCounts { get; } = new Dictionary<int, int>();
            public Dictionary<int, int> CallNewIndexCounts { get; } = new Dictionary<int, int>();
            public bool HasIndexer { get; set; } = true;

            public ProbeHandler(lua.State l, string metaName, ProbeObject target)
            {
                L = l;
                T = typeof(ProbeObject);
                MetaName = PCString.GetOrCreate(metaName);
                Target = target;
                _Handle = GCHandle.Alloc(this);
            }

            public void FillMetaTable(lua.State l)
            {
            }

            public ref byte Resolve(ref byte from, ref object objval, ref bool isobj, ref int dataSize, in byte ex)
            {
                return ref from;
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

            public int SearchMember(string key)
            {
                SearchCounts.TryGetValue(key, out int old);
                SearchCounts[key] = old + 1;

                if (key == "Value") return 0;
                if (key == "Name") return 1;
                if (key == "Const")
                {
                    L.pushinteger(4242);
                    return LuaExporter.SubMetaId_Const;
                }
                if (key == "[]") return HasIndexer ? 2 : LuaExporter.SubMetaId_NoSuchField;
                return LuaExporter.SubMetaId_NoSuchField;
            }

            public int CallIndex(lua.State l, int id)
            {
                CallIndexCounts.TryGetValue(id, out int old);
                CallIndexCounts[id] = old + 1;
                switch (id)
                {
                    case 0:
                        L.pushinteger(Target.Value);
                        return LuaExporter.SubMetaId_IndexerSuccess;
                    case 1:
                        L.pushlstringn(new CStringSpan(Target.Name ?? string.Empty));
                        return LuaExporter.SubMetaId_IndexerSuccess;
                    case 2:
                        L.pushinteger(L.tointeger(2) * 2);
                        return LuaExporter.SubMetaId_IndexerSuccess;
                    default:
                        return 0;
                }
            }

            public int CallNewIndex(lua.State l, int id)
            {
                CallNewIndexCounts.TryGetValue(id, out int old);
                CallNewIndexCounts[id] = old + 1;
                switch (id)
                {
                    case 0:
                        Target.Value = checked((int)L.tointeger(3));
                        return 1;
                    case 1:
                        Target.Name = L.tolstring(3).ToString();
                        return 1;
                    case 2:
                        Target.LastIndex = checked((int)L.tointeger(2));
                        Target.IndexValue = checked((int)L.tointeger(3));
                        return 1;
                    default:
                        return LuaExporter.SubMetaId_NoSuchField;
                }
            }

            public void Dispose()
            {
                if (_Handle.IsAllocated) _Handle.Free();
            }
        }

        private static lua.State NewState()
        {
            var L = lua.newstate();
            return L;
        }

        private static long RunInt(lua.State L, string script)
        {
            Assert.Equal(LuaTestUtil.LUA_OK, LuaTestUtil.DoString(L.L, script));
            long rv = L.tointeger(-1);
            L.pop(1);
            return rv;
        }

        private static void SetGlobalObject(lua.State L, object obj, ILuaTypeHandler handler, string name = "obj")
        {
            L.PushUserData(obj, handler);
            L.setglobal(PCString.GetOrCreate(name).CString);
        }

        [Fact]
        public void CommonIndex_ExtraFieldReadWrite()
        {
            var L = NewState();
            var target = new ProbeObject { Value = 1, Name = "n" };
            using var handler = new ProbeHandler(L, "LuaExporterMetaTests.Extra", target);
            SetGlobalObject(L, target, handler);

            Assert.Equal(77, RunInt(L, "obj.extra = 77; return obj.extra"));
            Assert.Equal(88, RunInt(L, "obj.extra = 88; return obj.extra"));

            lua.close(L);
        }

        [Fact]
        public void CommonIndex_KnownMemberReadAndWrite_UsesCache()
        {
            var L = NewState();
            var target = new ProbeObject { Value = 1, Name = "n" };
            using var handler = new ProbeHandler(L, "LuaExporterMetaTests.Known", target);
            SetGlobalObject(L, target, handler);

            long first = RunInt(L, "return obj.Value");
            Assert.Equal(1, handler.SearchCounts["Value"]);
            Assert.Equal(1, handler.CallIndexCounts[0]);
            Assert.Equal(1, first);
            Assert.Equal(1, RunInt(L, "return obj.Value"));
            Assert.Equal(1, handler.SearchCounts["Value"]);

            Assert.Equal(123, RunInt(L, "obj.Value = 123; return obj.Value"));
            Assert.Equal(123, target.Value);

            lua.close(L);
        }

        [Fact]
        public void CommonIndex_NoSuchField_CachedMissStillAllowsExtraField()
        {
            var L = NewState();
            var target = new ProbeObject { Value = 1, Name = "n" };
            using var handler = new ProbeHandler(L, "LuaExporterMetaTests.Miss", target);
            SetGlobalObject(L, target, handler);

            Assert.Equal(9, RunInt(L, "obj.missing = 9; return obj.missing or 0"));
            Assert.Equal(9, RunInt(L, "return obj.missing"));
            Assert.Equal(1, handler.SearchCounts["missing"]);

            lua.close(L);
        }

        [Fact]
        public void CommonIndex_ConstMemberPushesValueAndCachesIt()
        {
            var L = NewState();
            var target = new ProbeObject { Value = 1, Name = "n" };
            using var handler = new ProbeHandler(L, "LuaExporterMetaTests.Const", target);
            SetGlobalObject(L, target, handler);

            Assert.Equal(4242, RunInt(L, "return obj.Const"));
            Assert.Equal(4242, RunInt(L, "return obj.Const"));
            Assert.Equal(1, handler.SearchCounts["Const"]);

            lua.close(L);
        }

        [Fact]
        public void CommonIndex_NonStringKey_UsesIndexer()
        {
            var L = NewState();
            var target = new ProbeObject { Value = 1, Name = "n" };
            using var handler = new ProbeHandler(L, "LuaExporterMetaTests.Indexer", target);
            SetGlobalObject(L, target, handler);

            Assert.Equal(246, RunInt(L, "return obj[123]"));
            RunInt(L, "obj[7] = 14; return 0");
            Assert.Equal(14, target.IndexValue);
            Assert.Equal(7, target.LastIndex);
            Assert.Equal(1, handler.SearchCounts["[]"]);

            lua.close(L);
        }

        [Fact]
        public void CommonIndex_NonStringKey_NoIndexerFallsBackToExtraTable()
        {
            var L = NewState();
            var target = new ProbeObject { Value = 1, Name = "n" };
            using var handler = new ProbeHandler(L, "LuaExporterMetaTests.NoIndexer", target)
            {
                HasIndexer = false
            };
            SetGlobalObject(L, target, handler);

            Assert.Equal(321, RunInt(L, "local k={}; obj[k]=321; return obj[k]"));
            Assert.Equal(1, handler.SearchCounts["[]"]);

            lua.close(L);
        }

        [Fact]
        public void Adapter_InheritsExtraFields_WhenEnabled()
        {
            var L = NewState();
            var target = new ProbeObject { Value = 1, Name = "n" };
            using var handler = new ProbeHandler(L, "LuaExporterMetaTests.AdapterInherit", target)
            {
                ShouldInheritExtraFields = true
            };

            SetGlobalObject(L, target, handler, "obj");
            RunInt(L, "obj.ext = 123; return 0");

            L.getglobal(PCString.GetOrCreate("obj").CString);
            L.PushAdapter(-1, handler);
            L.setglobal(PCString.GetOrCreate("ad").CString);

            Assert.Equal(123, RunInt(L, "return ad.ext or 0"));
            lua.close(L);
        }

        [Fact]
        public void Adapter_DoesNotInheritExtraFields_WhenDisabled()
        {
            var L = NewState();
            var target = new ProbeObject { Value = 1, Name = "n" };
            using var handler = new ProbeHandler(L, "LuaExporterMetaTests.AdapterNoInherit", target)
            {
                ShouldInheritExtraFields = false
            };

            SetGlobalObject(L, target, handler, "obj");
            RunInt(L, "obj.ext = 123; return 0");

            L.getglobal(PCString.GetOrCreate("obj").CString);
            L.PushAdapter(-1, handler);
            L.setglobal(PCString.GetOrCreate("ad").CString);

            Assert.Equal(0, RunInt(L, "return ad.ext or 0"));
            lua.close(L);
        }
    }
}
