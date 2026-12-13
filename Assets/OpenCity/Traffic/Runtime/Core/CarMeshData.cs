using System;
using System.IO;

namespace OpenCity.Traffic
{
    /// <summary>
    /// A car mesh from tools/traffic/export-cars.mjs ("OCCAR1"): vertices in the OpenCity frame (right-handed, y up, +z forward) with a part id
    /// each, 16-bit triangle indices. Length, width and height are the bounds, MinZ the rear bumper's z.
    /// </summary>
    public sealed class CarMeshData
    {
        public float[] Position, Normal;
        public byte[] Part;
        public ushort[] Index;
        public float Length, Width, Height, MinZ;
        public int Vertices => Part.Length;
        public int Triangles => Index.Length / 3;

        public static CarMeshData Parse(byte[] bytes)
        {
            using (var r = new BinaryReader(new MemoryStream(bytes)))
            {
                var magic = r.ReadBytes(8);
                if (magic.Length != 8 || magic[0] != 'O' || magic[1] != 'C' || magic[2] != 'C' || magic[3] != 'A' || magic[4] != 'R' || magic[5] != '1')
                    throw new InvalidDataException("not an OCCAR1 car mesh");
                int vertices = (int)r.ReadUInt32(), indices = (int)r.ReadUInt32();
                var data = new CarMeshData { Length = r.ReadSingle(), Width = r.ReadSingle(), Height = r.ReadSingle(), MinZ = r.ReadSingle() };
                data.Position = new float[vertices * 3];
                data.Normal = new float[vertices * 3];
                data.Part = new byte[vertices];
                for (int i = 0; i < vertices; i++)
                {
                    for (int k = 0; k < 3; k++) data.Position[i * 3 + k] = r.ReadSingle();
                    for (int k = 0; k < 3; k++) data.Normal[i * 3 + k] = r.ReadSingle();
                    data.Part[i] = r.ReadByte();
                }
                data.Index = new ushort[indices];
                for (int i = 0; i < indices; i++) data.Index[i] = r.ReadUInt16();
                return data;
            }
        }
    }
}
