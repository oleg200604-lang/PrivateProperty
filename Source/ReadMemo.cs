using System;
using System.Collections.Generic;

namespace PrivateProperty
{
    // Cache belongs to its caller's read-only operation, never a global game cache.
    internal static class ReadMemo
    {
        internal static TValue Get<TKey, TValue>(Dictionary<TKey, TValue> values, TKey key, Func<TValue> calculate)
        {
            if (!values.TryGetValue(key, out TValue value))
                values[key] = value = calculate();
            return value;
        }
    }
}
