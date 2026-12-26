using System;
using System.IO;
using System.Net.Sockets;

namespace Kageyomi.Core.Multiplayer
{
   /// <summary>
   /// Общие чистые вспомогательные операции для <see cref="LanMatchHost"/> и <see cref="LanMatchClient"/>.
   /// </summary>
   internal static class LanSessionHelpers
   {
      public static bool IsTransportAbort(Exception error) =>
          error is IOException
          {
             InnerException: SocketException
             {
                SocketErrorCode: SocketError.ConnectionAborted or SocketError.ConnectionReset
             }
          };

      public static string NormalizeName(string? name, string fallback)
      {
         string trimmed = (name ?? string.Empty).Trim();
         return string.IsNullOrEmpty(trimmed) ? fallback : trimmed;
      }

      public static NetworkEnvelope CreateDisconnectEnvelope(string reason) => new()
      {
         Type = NetworkMessageType.Disconnect,
         Disconnect = new DisconnectPayload(reason)
      };
   }
}
