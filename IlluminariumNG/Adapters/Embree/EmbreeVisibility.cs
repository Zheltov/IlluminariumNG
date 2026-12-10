using System.Reflection;
using System.Runtime.InteropServices;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Adapters.Embree;

internal sealed class EmbreeVisibilityFactory : IRayVisibilityFactory
{
    public IRayVisibility Create(Room room, IReadOnlyList<InteriorElement> elements,
        CancellationToken cancellation = default)
    {
        try
        {
            cancellation.ThrowIfCancellationRequested();
            return new EmbreeVisibility(room, new ShadowGeometry(room, elements, cancellation), cancellation);
        }
        catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            throw new RayVisibilityException("Не удалось загрузить Intel Embree 4 или его нативные зависимости.", error);
        }
    }
}

internal sealed unsafe partial class EmbreeVisibility : IRayVisibility, IRayIntersections
{
    private const uint BarrierMask = 1;
    private const uint HorizontalMask = 2;
    private readonly ShadowGeometry _geometry;
    private readonly double _originX;
    private readonly double _originY;
    private readonly SceneTriangle[] _barriers;
    private readonly SceneTriangle[] _horizontal;
    private readonly uint _barrierGeometry;
    private static readonly Native.ProgressMonitor ContinueBuilding = (context, _) =>
        !((CancellationToken)GCHandle.FromIntPtr(context).Target!).IsCancellationRequested;

    private nint _device;
    private nint _scene;

    public EmbreeVisibility(Room room, ShadowGeometry geometry, CancellationToken cancellation)
    {
        _geometry = geometry;
        _originX = room.MinX;
        _originY = room.MinY;
        try
        {
            _device = Native.rtcNewDevice(0);
            Check(_device != 0);
            _scene = Native.rtcNewScene(_device);
            Check(_scene != 0);
            Native.rtcSetSceneFlags(_scene, 1 << 2); // RTC_SCENE_FLAG_ROBUST
            _barriers = [.. geometry.BarrierTriangles(cancellation)];
            _horizontal = [.. geometry.HorizontalTriangles(cancellation)];
            _barrierGeometry = AddMesh(_barriers, BarrierMask, cancellation);
            AddMesh(_horizontal, HorizontalMask, cancellation);
            CommitScene(cancellation);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void CommitScene(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!cancellation.CanBeCanceled)
        {
            Native.rtcCommitScene(_scene);
            Check();
            return;
        }

        var context = GCHandle.Alloc(cancellation);
        try
        {
            Native.rtcSetSceneProgressMonitorFunction(_scene, ContinueBuilding, GCHandle.ToIntPtr(context));
            Native.rtcCommitScene(_scene);
            cancellation.ThrowIfCancellationRequested();
            Check();
        }
        finally
        {
            Native.rtcSetSceneProgressMonitorFunction(_scene, null, 0);
            context.Free();
        }
    }

    private uint AddMesh(SceneTriangle[] triangles, uint mask, CancellationToken cancellation)
    {
        const int triangle = 0;
        const int index = 0;
        const int vertex = 1;
        const int uint3 = 0x5003;
        const int float3 = 0x9003;
        var mesh = Native.rtcNewGeometry(_device, triangle);
        Check(mesh != 0);
        try
        {
            var vertices = (float*)Native.rtcSetNewGeometryBuffer(mesh, vertex, 0, float3, 12, (nuint)triangles.Length * 3);
            var indices = (uint*)Native.rtcSetNewGeometryBuffer(mesh, index, 0, uint3, 12, (nuint)triangles.Length);
            Check(vertices != null && indices != null);
            for (var i = 0; i < triangles.Length; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var face = triangles[i];
                WriteVertex(vertices, face.A);
                WriteVertex(vertices + 3, face.B);
                WriteVertex(vertices + 6, face.C);
                vertices += 9;

                var first = (uint)i * 3;
                indices[0] = first;
                indices[1] = first + 1;
                indices[2] = first + 2;
                indices += 3;
            }

            Native.rtcSetGeometryMask(mesh, mask);
            Native.rtcCommitGeometry(mesh);
            var id = Native.rtcAttachGeometry(_scene, mesh);
            Check(id != uint.MaxValue);
            return id;
        }
        finally
        {
            Native.rtcReleaseGeometry(mesh);
        }
    }

    private void WriteVertex(float* vertex, ScenePoint point)
    {
        vertex[0] = (float)(point.X - _originX);
        vertex[1] = (float)(point.Y - _originY);
        vertex[2] = (float)point.Z;
    }

    public bool IsBlocked(ScenePoint source, ScenePoint target)
    {
        ObjectDisposedException.ThrowIf(_scene == 0, this);
        var dx = target.X - source.X;
        var dy = target.Y - source.Y;
        var dz = target.Z - source.Z;
        var length = double.Hypot(double.Hypot(dx, dy), dz);
        if (length <= 2 * ShadowGeometry.EndpointTolerance)
            return false;

        // The Embree C ABI requires each single ray to be 16-byte aligned.
        var storage = stackalloc byte[sizeof(Ray) + 15];
        var ray = (Ray*)(((nuint)storage + 15) & ~(nuint)15);
        var inset = ShadowGeometry.EndpointTolerance / length;
        *ray = new Ray
        {
            X = (float)(source.X - _originX),
            Y = (float)(source.Y - _originY),
            Z = (float)source.Z,
            Near = (float)inset,
            Far = Math.Min((float)(1 - inset), float.BitDecrement(1)),
            Dx = (float)dx,
            Dy = (float)dy,
            Dz = (float)dz,
            Mask = BarrierMask
        };
        Native.rtcOccluded1(_scene, ray, 0);
        return ray->Far < 0 || _geometry.BlocksDegenerateSegment(source, target, inset);
    }

    public RaySurfaceHit? Intersect(ScenePoint origin, ScenePoint direction)
    {
        ObjectDisposedException.ThrowIf(_scene == 0, this);
        var storage = stackalloc byte[sizeof(RayHit) + 15];
        var hit = (RayHit*)(((nuint)storage + 15) & ~(nuint)15);
        hit->Ray = new Ray
        {
            X = (float)(origin.X - _originX),
            Y = (float)(origin.Y - _originY),
            Z = (float)origin.Z,
            Near = (float)ShadowGeometry.EndpointTolerance,
            Far = float.PositiveInfinity,
            Dx = (float)direction.X,
            Dy = (float)direction.Y,
            Dz = (float)direction.Z,
            Mask = BarrierMask | HorizontalMask
        };
        hit->Geometry = uint.MaxValue;
        Native.rtcIntersect1(_scene, hit, 0);
        if (hit->Geometry == uint.MaxValue)
            return null;

        var triangle = (hit->Geometry == _barrierGeometry ? _barriers : _horizontal)[hit->Primitive];
        var back = triangle.Normal.Dot(direction) > 0;
        if (back && !triangle.DoubleSided)
            return null;

        var position = triangle.A + (triangle.B - triangle.A) * hit->U + (triangle.C - triangle.A) * hit->V;
        return new(position, back ? triangle.Normal * -1 : triangle.Normal, triangle.Surface with { Back = back });
    }

    private void Check(bool success = true)
    {
        var error = Native.rtcGetDeviceError(_device);
        if (!success || error != 0)
        {
            var detail = Marshal.PtrToStringUTF8(Native.rtcGetDeviceLastErrorMessage(_device));
            throw new RayVisibilityException($"Ошибка Intel Embree 4 ({error}). {detail}");
        }
    }

    public void Dispose()
    {
        if (_scene != 0)
        {
            Native.rtcReleaseScene(_scene);
            _scene = 0;
        }

        if (_device != 0)
        {
            Native.rtcReleaseDevice(_device);
            _device = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Ray
    {
        public float X, Y, Z, Near;
        public float Dx, Dy, Dz, Time;
        public float Far;
        public uint Mask, Id, Flags;
    }

    // The prefix is common to Embree 4 builds. Reserve space for the instance IDs
    // and optional instance-array fields following the geometry ID.
    [StructLayout(LayoutKind.Explicit, Size = 192)]
    private struct RayHit
    {
        [FieldOffset(0)] public Ray Ray;
        [FieldOffset(60)] public float U;
        [FieldOffset(64)] public float V;
        [FieldOffset(68)] public uint Primitive;
        [FieldOffset(72)] public uint Geometry;
    }

    private static partial class Native
    {
        private const string Library = "embree4";

        static Native()
        {
            NativeLibrary.SetDllImportResolver(typeof(Native).Assembly, Resolve);
        }

        private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (name != Library)
                return 0;

            var fileName = OperatingSystem.IsMacOS() ? "libembree4.dylib" : "embree4.dll";
            var bundled = Path.Combine(AppContext.BaseDirectory, fileName);
            if (File.Exists(bundled))
                return NativeLibrary.Load(bundled);
            if (Environment.GetEnvironmentVariable("ILLUMINARIUM_EMBREE_LIBRARY") is { Length: > 0 } path)
                return NativeLibrary.Load(path);
            return 0;
        }

        [LibraryImport(Library)] public static partial nint rtcNewDevice(nint config);
        [LibraryImport(Library)] public static partial void rtcReleaseDevice(nint device);
        [LibraryImport(Library)] public static partial int rtcGetDeviceError(nint device);
        [LibraryImport(Library)] public static partial nint rtcGetDeviceLastErrorMessage(nint device);
        [LibraryImport(Library)] public static partial nint rtcNewScene(nint device);
        [LibraryImport(Library)] public static partial void rtcReleaseScene(nint scene);
        [LibraryImport(Library)] public static partial void rtcSetSceneFlags(nint scene, int flags);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public delegate bool ProgressMonitor(nint context, double progress);

        [LibraryImport(Library)]
        public static partial void rtcSetSceneProgressMonitorFunction(nint scene, ProgressMonitor? monitor, nint context);
        [LibraryImport(Library)] public static partial void rtcCommitScene(nint scene);
        [LibraryImport(Library)] public static partial nint rtcNewGeometry(nint device, int type);
        [LibraryImport(Library)] public static partial void rtcReleaseGeometry(nint geometry);
        [LibraryImport(Library)] public static partial void rtcSetGeometryMask(nint geometry, uint mask);
        [LibraryImport(Library)]
        public static partial nint rtcSetNewGeometryBuffer(nint geometry, int type, uint slot,
            int format, nuint stride, nuint count);
        [LibraryImport(Library)] public static partial void rtcCommitGeometry(nint geometry);
        [LibraryImport(Library)] public static partial uint rtcAttachGeometry(nint scene, nint geometry);
        [LibraryImport(Library)] public static partial void rtcOccluded1(nint scene, Ray* ray, nint arguments);
        [LibraryImport(Library)] public static partial void rtcIntersect1(nint scene, RayHit* ray, nint arguments);
    }
}
