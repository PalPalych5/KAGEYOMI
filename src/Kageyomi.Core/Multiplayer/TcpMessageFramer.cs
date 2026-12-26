using System;
using System.Buffers.Binary;
using System.Collections.Generic;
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
   /// Настраивает строгую десериализацию net11.0 System.Text.Json для границы доверия.
   /// </summary>
   internal static class TcpMessageFramer
   {
      private static readonly JsonSerializerOptions DefaultOptions = CreateOptions(new DefaultActionCatalog());

      internal static JsonSerializerOptions CreateOptions(IActionCatalog catalog)
      {
         ArgumentNullException.ThrowIfNull(catalog);
         return new JsonSerializerOptions
         {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            MaxDepth = 32,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            Converters =
            {
               new JsonStringEnumConverter(allowIntegerValues: false),
               new ActionDefinitionByIdConverter(catalog),
               new NonNullReadOnlyListConverterFactory()
            }
         };
      }

      public static async Task WriteMessageAsync(
          NetworkStream stream,
          NetworkEnvelope envelope,
          SemaphoreSlim sendLock,
          CancellationToken cancellationToken,
          JsonSerializerOptions? options = null)
      {
         byte[] payload = JsonSerializer.SerializeToUtf8Bytes(envelope, options ?? DefaultOptions);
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
          CancellationToken cancellationToken,
          JsonSerializerOptions? options = null)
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

         try
         {
            var envelope = JsonSerializer.Deserialize<NetworkEnvelope>(payload, options ?? DefaultOptions);
            return envelope ?? throw new InvalidDataException("Получено пустое сетевое сообщение.");
         }
         catch (JsonException ex)
         {
            throw new InvalidDataException($"Некорректный формат сетевого JSON: {ex.Message}", ex);
         }
      }
   }

   /// <summary>
   /// Сериализует <see cref="ActionDefinition"/> как строковый Id и восстанавливает строго через каталог.
   /// Неизвестный или пустой Id превращается в <see cref="InvalidDataException"/>.
   /// </summary>
   internal sealed class ActionDefinitionByIdConverter(IActionCatalog catalog) : JsonConverter<ActionDefinition>
   {
      public override ActionDefinition Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
      {
         if (reader.TokenType != JsonTokenType.String)
            throw new InvalidDataException("Ожидался строковый идентификатор действия.");

         var id = reader.GetString();
         if (string.IsNullOrWhiteSpace(id))
            throw new InvalidDataException("Идентификатор действия не может быть пустым.");

         return catalog.GetById(id)
             ?? throw new InvalidDataException($"Сетевое сообщение ссылается на неизвестное действие '{id}'.");
      }

      public override void Write(Utf8JsonWriter writer, ActionDefinition value, JsonSerializerOptions options) =>
          writer.WriteStringValue(value.Id);
   }

   /// <summary>
   /// Гарантирует отсутствие null-элементов и неопределённых enum в десериализованных списках IReadOnlyList&lt;T&gt;.
   /// </summary>
   internal sealed class NonNullReadOnlyListConverterFactory : JsonConverterFactory
   {
      public override bool CanConvert(Type typeToConvert) =>
          typeToConvert.IsGenericType &&
          typeToConvert.GetGenericTypeDefinition() == typeof(IReadOnlyList<>);

      public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
      {
         var elementType = typeToConvert.GetGenericArguments()[0];
         return (JsonConverter)Activator.CreateInstance(
             typeof(NonNullReadOnlyListConverter<>).MakeGenericType(elementType))!;
      }

      private sealed class NonNullReadOnlyListConverter<T> : JsonConverter<IReadOnlyList<T>>
      {
         public override IReadOnlyList<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
         {
            if (reader.TokenType != JsonTokenType.StartArray)
               throw new InvalidDataException($"Ожидался JSON-массив для IReadOnlyList<{typeof(T).Name}>.");

            var items = new List<T>();
            bool checkNull = !typeof(T).IsValueType || Nullable.GetUnderlyingType(typeof(T)) is not null;

            while (reader.Read())
            {
               if (reader.TokenType == JsonTokenType.EndArray)
                  return items.ToArray();

               if (reader.TokenType == JsonTokenType.Null && checkNull)
                  throw new InvalidDataException($"Сетевой массив IReadOnlyList<{typeof(T).Name}> содержит элемент null.");

               var item = JsonSerializer.Deserialize<T>(ref reader, options);
               if (checkNull && item is null)
                  throw new InvalidDataException($"Сетевой массив IReadOnlyList<{typeof(T).Name}> содержит элемент null.");

               items.Add(item!);
            }

            throw new InvalidDataException($"Неожиданный конец JSON-массива IReadOnlyList<{typeof(T).Name}>.");
         }

         public override void Write(Utf8JsonWriter writer, IReadOnlyList<T> value, JsonSerializerOptions options)
         {
            writer.WriteStartArray();
            for (int i = 0; i < value.Count; i++)
               JsonSerializer.Serialize(writer, value[i], options);
            writer.WriteEndArray();
         }
      }
   }
}
