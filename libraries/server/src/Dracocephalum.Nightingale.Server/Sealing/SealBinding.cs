using System.Buffers.Binary;
using System.Text;

namespace Dracocephalum.Nightingale.Server.Sealing;

/// <summary>
/// Where a sealed secret is stored. It is authenticated with the secret and not stored in it, so a
/// sealed secret copied into another row, column or table does not open there.
/// </summary>
/// <param name="Table">The table's name as the model has it, which a rename of the table in a database does not change.</param>
/// <param name="Column">The property's name as the model has it.</param>
/// <param name="Row">The row's id.</param>
internal readonly record struct SealBinding(string Table, string Column, Guid Row)
{
    /// <summary>Writes the binding as the bytes that are authenticated: each name with its length before it, so that no two bindings write the same bytes.</summary>
    public byte[] ToBytes()
    {
        ArgumentException.ThrowIfNullOrEmpty(Table);
        ArgumentException.ThrowIfNullOrEmpty(Column);
        var table = Encoding.UTF8.GetBytes(Table);
        var column = Encoding.UTF8.GetBytes(Column);
        var bytes = new byte[sizeof(int) + table.Length + sizeof(int) + column.Length + 16];
        var rest = bytes.AsSpan();
        BinaryPrimitives.WriteInt32BigEndian(rest, table.Length);
        table.CopyTo(rest[sizeof(int)..]);
        rest = rest[(sizeof(int) + table.Length)..];
        BinaryPrimitives.WriteInt32BigEndian(rest, column.Length);
        column.CopyTo(rest[sizeof(int)..]);
        rest = rest[(sizeof(int) + column.Length)..];

        // Big-endian, so the bytes are the same on every platform.
        Row.TryWriteBytes(rest, bigEndian: true, out _);
        return bytes;
    }
}
