using System;
using System.Collections.Generic;
using System.Linq;

namespace TestBuilder.Domain.Modbus;

internal static class LoopDevices
{
    // Null is a range from an older profile. An empty selection must never expand to that range.
    public static byte[] Resolve(byte from, byte to, byte step, IEnumerable<byte>? selection)
    {
        if (selection != null) return selection.Distinct().Order().ToArray();
        var ids = new List<byte>();
        for (var id = (int)from; id <= to; id += Math.Max(1, (int)step))
            ids.Add((byte)id);
        return ids.ToArray();
    }
}
