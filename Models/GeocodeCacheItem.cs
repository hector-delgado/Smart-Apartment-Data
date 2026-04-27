using Amazon.DynamoDBv2.DataModel;

namespace SmartApartmentData.Models
{
    /// <summary>
    /// DynamoDB representation of a cached Google Geocoding API response.
    ///
    /// Table schema (Smart-Apartment-Data-Table):
    ///   - PK  NormalizedAddress    (String)  lowercase, trimmed, no internal spaces.
    ///   - SK  GeocodeCache         (String)  constant value <see cref="SortKeyValue"/>.
    ///   - HumanReadableAddress     (String)  original address as received from the caller.
    ///   - GoogleResponse           (String)  raw JSON body returned by the Google Geocoding API.
    ///   - LastFetchedDate          (String)  UTC timestamp of the most recent successful Google call.
    ///   - ExpiresAt                (Number)  epoch seconds; configured as the table's TTL attribute.
    ///
    /// The default table name is provided here so the model is self-describing for local
    /// development and tests. Production callers should override it at runtime via
    /// <c>DynamoDBOperationConfig.OverrideTableName</c>, sourced from the
    /// <c>DYNAMODB_TABLE_NAME</c> environment variable.
    /// </summary>
    [DynamoDBTable("Smart-Apartment-Data-Table")]
    public class GeocodeCacheItem
    {
        /// <summary>
        /// Constant sort-key value used for every cache item in this table.
        /// Centralized here so application code never duplicates the literal.
        /// </summary>
        public const string SortKeyValue = "CACHE_GEOCODE";

        /// <summary>
        /// Partition key. Address after normalization (lower-cased, trimmed, internal spaces removed).
        /// </summary>
        [DynamoDBHashKey("NormalizedAddress")]
        public string NormalizedAddress { get; set; } = string.Empty;

        /// <summary>
        /// Sort key. Always equals <see cref="SortKeyValue"/>; allows the table to be extended
        /// with additional entity types in the future without a migration.
        /// </summary>
        [DynamoDBRangeKey("GeocodeCache")]
        public string GeocodeCache { get; set; } = SortKeyValue;

        /// <summary>
        /// Original address string exactly as the caller supplied it (preserved for observability).
        /// </summary>
        [DynamoDBProperty("HumanReadableAddress")]
        public string HumanReadableAddress { get; set; } = string.Empty;

        /// <summary>
        /// Raw JSON response body returned by the Google Geocoding API.
        /// </summary>
        [DynamoDBProperty("GoogleResponse")]
        public string GoogleResponse { get; set; } = string.Empty;

        /// <summary>
        /// UTC timestamp of the most recent successful Google call. Used by the application-level
        /// 30-day freshness check (DynamoDB TTL is best-effort and may lag, so it is only used for
        /// opportunistic cleanup).
        /// </summary>
        [DynamoDBProperty("LastFetchedDate")]
        public DateTime LastFetchedDate { get; set; }

        /// <summary>
        /// Unix epoch seconds after which DynamoDB's TTL background process may delete the item.
        /// Set to <c>LastFetchedDate + 30 days</c> when the item is written.
        /// </summary>
        [DynamoDBProperty("ExpiresAt")]
        public long ExpiresAt { get; set; }
    }
}
