using Mod.LowLevel;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using lua = Mod.Lua.LuaLib;

namespace Mod.Lua
{
    public interface ILuaHandle
    {
        IntPtr R { get; }
    }
    public interface ILuaTypeRef
    {
        Type T { get; }
    }
    public interface ILuaTypeHandler : ILuaHandle, ILuaTypeRef
    {
        // For lua to reg type metatable. Normally set to T.FullName. Set to null to avoid auto reg metatable.
        PCString MetaName { get; }
        // Fill a metatable. the metatable will be on top of the State l.
        void FillMetaTable(lua.State l);
        bool? IsBlittable { get; }

        // Indicating whether to keep a no-such-field cache or not.
        bool IsMetaComplete { get; }
        // return 0-failed (no push), 1-success (pushed result), -1-key type mismatch
        int CallIndex(lua.State l, int id);
        // return: 0-failed, 1-success, -1-key type mismatch
        int CallNewIndex(lua.State l, int id);
        int SearchMember(string key);
    }
    public interface ILuaTypeAdapter : ILuaTypeHandler
    {
        bool ShouldInheritExtraFields { get; }
        ref byte Resolve(ref byte from, ref object objval, ref bool isobj, ref int dataSize, in byte ex);
        Type AdapterExType { get; }
        bool CalculateEx(Type typeEx, ref byte resultEx, in byte selfEx);
    }
    public abstract class SelfHandled : ILuaHandle
    {
        protected IntPtr _R;
        public IntPtr R => _R;
        protected internal SelfHandled()
        {
            _R = GCHandle.ToIntPtr(GCHandle.Alloc(this));
        }
    }

    internal static partial class LuaExporter
    {
        public const int SubMetaId_NoSuchField = -1;
        public const int SubMetaId_Const = -2;
        public const int SubMetaId_Indexer = -3;
        public const int SubMetaId_IndexerFail = 0;
        public const int SubMetaId_IndexerSuccess = 1;
    }

    public partial class LuaTypeHandler : SelfHandled, ILuaTypeAdapter
    {
        protected LuaTypeHandler() { }
        protected LuaTypeHandler(Type t)
        {
            T = t;
            MetaName = t.FullName;
            IsBlittable = UnsafeEx.IsBlittable(t);
        }
        protected LuaTypeHandler(Type t, string metaname, bool blittable)
        {
            T = t;
            MetaName = metaname;
            IsBlittable = blittable;
        }

        public PCString MetaName { get; protected set; }
        public bool? IsBlittable { get; protected set; }
        public Type T { get; protected set; }
        public bool ShouldInheritExtraFields { get; protected set; }

        public bool IsMetaComplete { get; protected set; }

        public interface IIndexer
        {
            int CallIndex(lua.State l);
            int CallNewIndex(lua.State l);
        }
        protected internal struct IndexerInfo
        {
            public IIndexer Indexer;
            public object Callable;
        }

        protected internal Dictionary<string, int> _IndexerMap = new Dictionary<string, int>();
        protected internal List<IndexerInfo> _IndexerList = new List<IndexerInfo>();
        protected internal IndexerInfo GetIndexer(int id)
        {
            lock (_IndexerList)
            {
                if (id >= 0 && id < _IndexerList.Count)
                {
                    return _IndexerList[id];
                }
            }
            return default;
        }
        protected internal int TryAddIndexer(string key, IndexerInfo indexer)
        {
            lock (_IndexerList)
            {
                if (!_IndexerMap.TryGetValue(key, out int id))
                {
                    id = _IndexerList.Count;
                    _IndexerMap[key] = id;
                    _IndexerList.Add(indexer);
                }
                return id;
            }
        }

        public int CallIndex(lua.State l, int id)
        {
            var iinfo = GetIndexer(id);
            if (iinfo.Indexer != null)
            {
                return iinfo.Indexer.CallIndex(l);
            }
            return LuaExporter.SubMetaId_NoSuchField;
        }

        public int CallNewIndex(lua.State l, int id)
        {
            var iinfo = GetIndexer(id);
            if (iinfo.Indexer != null)
            {
                return iinfo.Indexer.CallNewIndex(l);
            }
            return LuaExporter.SubMetaId_NoSuchField;
        }

        public void FillMetaTable(lua.State l)
        {
            //throw new NotImplementedException();
        }

        public int SearchMember(string key)
        {
            lock (_IndexerList)
            {
                if (_IndexerMap.TryGetValue(key, out int id))
                {
                    return id;
                }
            }

            var members = T.GetMember(key, BindingFlags.Public | BindingFlags.Instance);
            if (members.Length > 0)
            {
                switch (members[0])
                {
                    case FieldInfo fi:
                        {
                            var gitype = typeof(FieldIndexer<>);
                            var itype = gitype.MakeGenericType(fi.FieldType);
                            FieldIndexer indexer;
                            try
                            {
                                indexer = UnsafeEx.GetUninitializedObject(itype) as FieldIndexer;
                                indexer.Init(fi.FieldType, fi.GetFieldOffset());
                            }
                            catch
                            {
                                indexer = new FieldIndexerCommon(fi);
                            }
                            return TryAddIndexer(key, new IndexerInfo { Indexer = indexer, Callable = null });
                        }
                }
            }
            return LuaExporter.SubMetaId_NoSuchField;
        }
        public ref byte Resolve(ref byte from, ref object objval, ref bool isobj, ref int dataSize, in byte ex)
        {
            if (Ref.IsEmpty(ref from))
            {
                return ref from;
            }
            int offset = Ref.ConvertRef<byte, int>(ref Ref.Unprotect(in ex));
            dataSize = -1;
            ref byte resolved = ref from;
            if (isobj && objval != null)
            {
                resolved = ref objval.GetFieldRef<byte>(offset);
            }
            else
            {
                resolved = ref from.AddByteOffset(offset);
            }

            if (T != null && !T.IsValueType)
            { // ref to a object field.
                objval = Ref.ConvertRef<byte, object>(ref resolved);
                isobj = true;
            }
            else
            {
                objval = null;
                isobj = false;
            }

            return ref resolved;
        }
        private static readonly Type _AdapterExType = typeof(FieldOffset);
        public Type AdapterExType => _AdapterExType;
        public bool CalculateEx(Type typeEx, ref byte resultEx, in byte selfEx)
        {
            if (T != null && !T.IsValueType)
            { // object should be adapter root.
                return false;
            }
            if (typeEx == _AdapterExType)
            {
                if (!Ref.IsEmpty(ref resultEx) && !Ref.IsEmpty(ref Ref.Unprotect(in selfEx)))
                {
                    Ref.ConvertRef<byte, int>(ref resultEx) += Ref.ConvertRef<byte, int>(ref Ref.Unprotect(in selfEx));
                }
                return true;
            }
            else
            {
                return false;
            }
        }
    }

    public partial class LuaTypeHandler
    {
        protected internal static Dictionary<Type, LuaTypeHandler> _Handlers = new Dictionary<Type, LuaTypeHandler>();
        public static LuaTypeHandler Get(Type t)
        {
            lock (_Handlers)
            {
                if (_Handlers.TryGetValue(t, out var handler))
                {
                    return handler;
                }
                handler = new LuaTypeHandler(t);
                _Handlers[t] = handler;
                return handler;
            }
        }

        public static ref T GetFieldRef<T>(ref byte addr, object objval, bool isobj, int fieldOffset)
        {
            if (isobj)
            {
                return ref objval.GetFieldRef<T>(fieldOffset);
            }
            return ref Ref.ConvertRef<byte, T>(ref UnsafeEx.AddByteOffset(ref addr, fieldOffset));
        }
    }

    public partial class LuaTypeHandler
    {
        public abstract class FieldIndexer : IIndexer
        {
            protected FieldIndexer(Type fieldType, int offset)
            {
                Init(fieldType, offset);
            }
            protected FieldIndexer(LuaTypeHandler fieldHandler, int offset)
            {
                Init(fieldHandler, offset);
            }
            protected FieldIndexer() { }
            protected internal void Init(Type fieldType, int offset)
            {
                _FieldType = fieldType;
                _FieldTypeHandler = LuaTypeHandler.Get(fieldType);
                _Offset = offset;
                _IsFieldValueType = fieldType.IsValueType;
            }
            protected internal void Init(LuaTypeHandler fieldHandler, int offset)
            {
                _FieldType = fieldHandler.T;
                _FieldTypeHandler = fieldHandler;
                _Offset = offset;
                _IsFieldValueType = _FieldType.IsValueType;
            }

            protected Type _FieldType;
            protected LuaTypeHandler _FieldTypeHandler;
            protected int _Offset;
            protected bool _IsFieldValueType;

            public abstract int CallIndex(lua.State l);
            public abstract int CallNewIndex(lua.State l);
        }
        public class FieldIndexerCommon : FieldIndexer
        {
            public FieldIndexerCommon(Type fieldType, int offset) : base(fieldType, offset)
            {
            }
            public FieldIndexerCommon(FieldInfo fi) : this(fi.FieldType, fi.GetFieldOffset())
            {
            }


            public override int CallIndex(lua.State l)
            {
                ref byte addr = ref l.GetUserDataAddress(1, out var objval, out bool isobj, out int datasize);
                if (isobj && objval == null || Ref.IsEmpty(ref addr))
                {
                    return 0;
                }
                var fieldHandler = _FieldTypeHandler;
                if (_IsFieldValueType)
                {
                    int finaloffset = 0;
                    l.PushAdapterParent(1, ref Ref.ConvertRef<int, byte>(ref finaloffset));
                    l.PushAdapter(-1, fieldHandler, finaloffset + _Offset);
                    return 1;
                }
                else
                {
                    ref object field = ref GetFieldRef<object>(ref addr, objval, isobj, _Offset);
                    l.PushObject(field, _FieldTypeHandler);
                    return 1;
                }
            }
            public override int CallNewIndex(lua.State l)
            {
                if (_IsFieldValueType)
                {
                    ref byte src = ref l.GetAddress(3, out int ltype, out object objval, out bool isfieldobj, out long ival, out double nval);
                    if (Ref.IsEmpty(ref src))
                    {
                        return 0;
                    }
                    else if (isfieldobj)
                    {
                        if (objval == null)
                        {
                            return 0;
                        }
                        else if (objval.GetType() == _FieldType)
                        {
                            src = ref objval.Unbox<byte>();
                        }
                        else
                        {
                            return 0;
                        }
                    }
                    else if (ltype == lua.TUSERDATA)
                    {
                        if (l.GetUserDataType(3) != _FieldType)
                        {
                            return 0;
                        }
                    }
                    else
                    {
                        src = ref Ref.Unprotect(in lua.TryConvertPrimitiveValueType(ref src, ltype, _FieldType, ref ival, ref nval, out _, out bool success));
                        if (!success)
                        {
                            return 0;
                        }
                    }

                    ref byte addr = ref l.GetUserDataAddress(1, out objval, out bool isobj, out int datasize);
                    ref byte rfield = ref GetFieldRef<byte>(ref addr, objval, isobj, _Offset);
                    UnsafeEx.MemCopy(ref rfield, 0, ref src, 0, UnsafeEx.Size(_FieldType));
                    return 1;
                }
                else
                {
                    object value = l.GetLua<object>(3);
                    if (value != null && !_FieldType.IsInstanceOfType(value))
                    {
                        return 0;
                    }
                    ref byte addr = ref l.GetUserDataAddress(1, out var objval, out bool isobj, out int datasize);
                    ref object rfield = ref GetFieldRef<object>(ref addr, objval, isobj, _Offset);
                    rfield = value;
                    return 1;
                }
            }
        }
        public class FieldIndexer<FieldType> : FieldIndexer
        {
            public FieldIndexer(int offset) : base(typeof(FieldType), offset)
            {
            }
            public FieldIndexer(FieldInfo fi) : this(fi.GetFieldOffset())
            {
            }
            protected internal FieldIndexer() { }

            public override int CallIndex(lua.State l)
            {
                ref byte addr = ref l.GetUserDataAddress(1, out var objval, out bool isobj, out int datasize);
                if (isobj && objval == null || Ref.IsEmpty(ref addr))
                {
                    return 0;
                }
                var fieldHandler = _FieldTypeHandler;
                if (_IsFieldValueType)
                {
                    int finaloffset = 0;
                    l.PushAdapterParent(1, ref Ref.ConvertRef<int, byte>(ref finaloffset));
                    l.PushAdapter(-1, fieldHandler, finaloffset + _Offset);
                    return 1;
                }
                else
                {
                    ref FieldType field = ref GetFieldRef<FieldType>(ref addr, objval, isobj, _Offset);
                    FieldType value = field;
                    l.PushObject(value, _FieldTypeHandler);
                    return 1;
                }
            }
            public override int CallNewIndex(lua.State l)
            {
                if (!l.GetLua(3, out FieldType value))
                {
                    return 0;
                }
                ref byte addr = ref l.GetUserDataAddress(1, out var objval, out bool isobj, out int datasize);
                ref FieldType rfield = ref GetFieldRef<FieldType>(ref addr, objval, isobj, _Offset);
                rfield = value;
                return 1;
            }
        }
    }
}
