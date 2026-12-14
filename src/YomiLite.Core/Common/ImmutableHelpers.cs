using System.Collections.Generic;
using System.Collections.Immutable;

namespace YomiLite.Core
{
   internal static class ImmutableHelpers
   {
      public static IReadOnlyList<T> Freeze<T>(IEnumerable<T>? source) => source switch
      {
         null => ImmutableArray<T>.Empty,
         ImmutableArray<T> imm => imm.IsDefault ? ImmutableArray<T>.Empty : imm,
         IImmutableList<T> immList => immList,
         IReadOnlyCollection<T> col when col.Count == 0 => ImmutableArray<T>.Empty,
         _ => source.ToImmutableArray()
      };
   }
}