using Mod.LowLevel;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Mod.Lua
{
    [Flags]
    internal enum LuaUserDataFlags : uint
    {
        UserDataKind = 3,
        ValueType = 0,
        Object = 1,
        UnionRef = 2,
        Adapter = 3,
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LuaUserDataHeader
    {
        public int UserDataSize;
        public LuaUserDataFlags Flags;
        public IntPtr TypeHandle;

        public static readonly int Size = UnsafeEx.RawSize<LuaUserDataHeader>();
        public LuaUserDataHeader(int size)
        {
            UserDataSize = size > 0 ? size : Size;
            Flags = 0;
            TypeHandle = default;
        }
        public LuaUserDataHeader(int size, LuaUserDataFlags flags)
        {
            UserDataSize = size > 0 ? size : Size;
            Flags = flags;
            TypeHandle = default;
        }
        public LuaUserDataHeader(int size, LuaUserDataFlags flags, IntPtr typeHandle)
        {
            UserDataSize = size > 0 ? size : Size;
            Flags = flags;
            TypeHandle = typeHandle;
        }

        public ref byte GetDataAddress()
        {
            if (UserDataSize > Size)
            {
                return ref Ref.Unprotect(in this.GetHeadRef().AddByteOffset(Size));
            }
            else
            {
                return ref Ref.GetEmptyRef<byte>();
            }
        }
        public ref T GetDataRef<T>()
        {
            return ref UnsafeEx.ConvertRef<byte, T>(ref GetDataAddress());
        }

        public ILuaTypeHandler TypeHandler => TypeHandle == IntPtr.Zero ? null : GCHandle.FromIntPtr(TypeHandle).Target as ILuaTypeHandler;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LuaUserDataValueType<T>
    {
        public LuaUserDataHeader Header;
        public T Data;

        public static readonly int Size = LuaUserDataHeader.Size + UnsafeEx.RawSize<T>();
        public LuaUserDataValueType(T value)
        {
            Header = new LuaUserDataHeader(Size, LuaUserDataFlags.ValueType);
            Data = value;
        }
        public LuaUserDataValueType(T value, IntPtr typeHandle) : this(value)
        {
            Header.TypeHandle = typeHandle;
        }

        public ILuaTypeHandler TypeHandler => Header.TypeHandler;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LuaUserData : IDisposable
    {
        public LuaUserDataHeader Header;
        public IntPtr ObjectHandle;

        public static readonly int Size = LuaUserDataHeader.Size + IntPtr.Size;

        public ILuaTypeHandler TypeHandler => Header.TypeHandler;
        public object TargetObject => ObjectHandle == IntPtr.Zero ? null : GCHandle.FromIntPtr(ObjectHandle).Target;

        public LuaUserData(object obj)
        {
            Header = new LuaUserDataHeader(Size, LuaUserDataFlags.Object);
            ObjectHandle = obj == null ? IntPtr.Zero : GCHandle.ToIntPtr(GCHandle.Alloc(obj));
        }
        public LuaUserData(object obj, IntPtr typeHandle) : this(obj)
        {
            Header.TypeHandle = typeHandle;
        }
        public void Dispose()
        {
            if (ObjectHandle != IntPtr.Zero)
            {
                var gchandle = GCHandle.FromIntPtr(ObjectHandle);
                // Notice: the object's dispose should be managed outside the lua wrapper.
                //if (gchandle.Target is IDisposable disp)
                //{
                //    disp.Dispose();
                //}
                gchandle.Free();
                ObjectHandle = IntPtr.Zero;
            }
        }
        public object GetTargetAndDispose()
        {
            object target = null;
            if (ObjectHandle != IntPtr.Zero)
            {
                var gchandle = GCHandle.FromIntPtr(ObjectHandle);
                target = gchandle.Target;
                gchandle.Free();
                ObjectHandle = IntPtr.Zero;
            }
            return target;
        }
        public T GetTargetAndDispose<T>()
        {
            if (GetTargetAndDispose() is T rv)
            {
                return rv;
            }
            else
            {
                return default;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LuaUserDataUnionRef<T>
    {
        public LuaUserDataHeader Header;
        public UnionRef<T> R;

        public static readonly int Size = LuaUserDataHeader.Size + UnsafeEx.RawSize<UnionRef<T>>();
        public LuaUserDataUnionRef(UnionRef<T> r)
        {
            Header = new LuaUserDataHeader(Size, LuaUserDataFlags.UnionRef);
            R = r;
        }
        public LuaUserDataUnionRef(UnionRef<T> r, IntPtr typeHandle) : this(r)
        {
            Header.TypeHandle = typeHandle;
        }

        public ILuaTypeHandler TypeHandler => Header.TypeHandler;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LuaUserDataUnionRef
    {
        public LuaUserDataHeader Header;
        public UnionRef R;

        public static readonly int Size = LuaUserDataHeader.Size + UnsafeEx.RawSize<UnionRef>();
        public LuaUserDataUnionRef(UnionRef r)
        {
            Header = new LuaUserDataHeader(Size, LuaUserDataFlags.UnionRef);
            R = r;
        }
        public LuaUserDataUnionRef(UnionRef r, IntPtr typeHandle) : this(r)
        {
            Header.TypeHandle = typeHandle;
        }

        public ILuaTypeHandler TypeHandler => Header.TypeHandler;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LuaUserDataAdapter
    {
        public LuaUserDataHeader Header;

        public static readonly int Size = LuaUserDataHeader.Size;
        public LuaUserDataAdapter(IntPtr adapterHandle)
        {
            Header = new LuaUserDataHeader(Size, LuaUserDataFlags.Adapter, adapterHandle);
        }

        public ILuaTypeHandler TypeHandler => Header.TypeHandler;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LuaUserDataAdapter<EX> where EX : unmanaged
    {
        public LuaUserDataHeader Header;
        public EX Extra;

        public static readonly int Size = LuaUserDataHeader.Size + UnsafeEx.RawSize<EX>();
        public LuaUserDataAdapter(IntPtr adapterHandle, EX extra)
        {
            Header = new LuaUserDataHeader(Size, LuaUserDataFlags.Adapter, adapterHandle);
            Extra = extra;
        }

        public ILuaTypeHandler TypeHandler => Header.TypeHandler;
    }
}
