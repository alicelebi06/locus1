using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace Locus.Services
{
    /// <summary>
    /// SQL Server (LocusDb) bağlantı yardımcısı. Bağlantı dizesi appsettings / user-secrets içindeki
    /// "ConnectionStrings:DefaultConnection" değerinden okunur.
    /// </summary>
    public class LocusDb
    {
        private readonly string _connectionString;

        private readonly ILogger<LocusDb> _logger;

        public LocusDb(IConfiguration configuration, ILogger<LocusDb> logger)
        {
            _logger = logger;
            var raw = configuration.GetConnectionString("DefaultConnection")
                      ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection ayarı bulunamadı.");

            // SQL Express / LocalDB boşta kalınca veritabanını kapatır (AUTO_CLOSE) ya da örneği durdurur; ilk bağlantı
            // birkaç saniye sürebilir. Çok kısa zaman aşımı "arada bir" bağlantı hatasına yol açtığı için en az 15 sn kullanılır.
            var builder = new SqlConnectionStringBuilder(raw);
            if (builder.ConnectTimeout < 15) builder.ConnectTimeout = 15;
            if (builder.ConnectRetryCount < 2) builder.ConnectRetryCount = 2;
            _connectionString = builder.ConnectionString;
        }

        /// <summary>
        /// Yeni bir bağlantı açar, verilen işlemi çalıştırır ve bağlantıyı kapatır.
        /// Bağlantı açılırken oluşan geçici hatalarda (sunucu uyanıyor, ağ kesintisi) 3 kez artan beklemeyle yeniden dener.
        /// Komutların kendisi yeniden denenmez (aynı kaydın iki kez eklenmemesi için).
        /// </summary>
        public async Task<T> RunAsync<T>(Func<SqlConnection, Task<T>> action)
        {
            await using var conn = new SqlConnection(_connectionString);
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    await conn.OpenAsync();
                    break;
                }
                catch (SqlException ex) when (attempt < 3 && IsTransient(ex))
                {
                    _logger.LogWarning("Veritabanı bağlantısı açılamadı (deneme {Attempt}, SQL {Number}); yeniden deneniyor.", attempt, ex.Number);
                    SqlConnection.ClearPool(conn);
                    await Task.Delay(400 * attempt);
                }
            }
            return await action(conn);
        }

        /// <summary>Bağlantı kurulamaması / zaman aşımı gibi geçici SQL hataları.</summary>
        public static bool IsTransient(SqlException ex) => ex.Number is
            -2 or 2 or 53 or 121 or 233 or 64 or 10053 or 10054 or 10060 or 10061 or 11001 or 4060 or 40 or 1205 or 40613 or 40197 or 40501;

        /// <summary>Kısıt ihlali (aynı kayıt zaten var / bağlı kayıt yok): 2627, 2601 benzersizlik, 547 yabancı anahtar / CHECK.</summary>
        public static bool IsConstraintViolation(SqlException ex) => ex.Number is 2627 or 2601 or 547;

        /// <summary>Metin kolon boyutundan uzun ("String or binary data would be truncated").</summary>
        public static bool IsTruncation(SqlException ex) => ex.Number is 2628 or 8152;

        /// <summary>Şema eski: kolon / tablo / yordam bulunamadı ya da parametre uyuşmuyor (LocusDb.sql yeniden çalıştırılmalı).</summary>
        public static bool IsSchemaMismatch(SqlException ex) => ex.Number is 207 or 208 or 2812 or 8144 or 201 or 213 or 4121;

        /// <summary>Okuyucudaki satırı kolon adına göre güvenle okur (NULL kolonlarda varsayılanı döner).</summary>
        public sealed class Row
        {
            private readonly DbDataReader _reader;
            private readonly HashSet<string> _columns;

            public Row(DbDataReader reader)
            {
                _reader = reader;
                _columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            }

            public T Get<T>(string name, T fallback)
            {
                if (!_columns.Contains(name)) return fallback;
                int i = _reader.GetOrdinal(name);
                if (_reader.IsDBNull(i)) return fallback;
                var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
                return (T)Convert.ChangeType(_reader.GetValue(i), target);
            }
        }

        public static async Task<List<T>> ReadAllAsync<T>(SqlCommand cmd, Func<Row, T> map)
        {
            var list = new List<T>();
            await using var reader = await cmd.ExecuteReaderAsync();
            var row = new Row(reader);
            while (await reader.ReadAsync()) list.Add(map(row));
            return list;
        }
    }
}
