using System;
using System.Buffers.Binary;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Kageyomi.Core.Multiplayer
{
   /// <summary>
   /// Кадрирование сообщений поверх TCP: 4-байтовый little-endian префикс длины + UTF-8 JSON.
   /// </summary>
   internal static class TcpMessageFramer
   {
      private static readonly JsonSerializerOptions JsonOptions = new()
      {
         PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
         MaxDepth = 32,
         Converters = { new JsonStringEnumConverter() }
      };

      public static async Task WriteMessageAsync(
          NetworkStream stream,
          NetworkEnvelope envelope,
          SemaphoreSlim sendLock,
          CancellationToken cancellationToken)
      {
         byte[] payload = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);
         if (payload.Length == 0 || payload.Length > NetworkProtocolConstants.MaxFrameSizeBytes)
            throw new InvalidDataException($"Недопустимый размер сетевого сообщения: {payload.Length} байт.");

         byte[] header = new byte[4];
         BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);

         await sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
         try
         {
            cancellationToken.ThrowIfCancellationRequested();
            await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
            await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
         }
         finally
         {
            sendLock.Release();
         }
      }

      /// <summary>
      /// Возвращает null при корректном закрытии соединения (EOF на границе сообщения).
      /// </summary>
      public static async Task<NetworkEnvelope?> ReadMessageAsync(
          NetworkStream stream,
          CancellationToken cancellationToken)
      {
         byte[] header = new byte[4];
         int offset = 0;

         while (offset < 4)
         {
            int read = await stream.ReadAsync(header.AsMemory(offset, 4 - offset), cancellationToken)
                .ConfigureAwait(false);

            if (read == 0)
            {
               if (offset == 0)
                  return null;

               throw new EndOfStreamException("Соединение разорвано при чтении заголовка сообщения.");
            }

            offset += read;
         }

         int length = BinaryPrimitives.ReadInt32LittleEndian(header);
         if (length <= 0 || length > NetworkProtocolConstants.MaxFrameSizeBytes)
            throw new InvalidDataException($"Недопустимая длина входящего сообщения: {length} байт.");

         byte[] payload = new byte[length];
         await stream.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);

         var envelope = JsonSerializer.Deserialize<NetworkEnvelope>(payload, JsonOptions);
         return envelope ?? throw new InvalidDataException("Получено пустое сетевое сообщение.");
      }
   }
}