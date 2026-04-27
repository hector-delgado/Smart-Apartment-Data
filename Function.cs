using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Lambda.APIGatewayEvents;
using Amazon.Lambda.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

[assembly: LambdaSerializer(typeof(Amazon.Lambda.Serialization.SystemTextJson.DefaultLambdaJsonSerializer))]

namespace Smart_Apartment_Data
{
    public class Function
    {
        private const string AddressQueryParameterName = "address";
        private const string GoogleGeoApiKeyEnvironmentVariable = "GOOGLE_GEO_API_KEY";
        private const string DynamoDbTableNameEnvironmentVariable = "DYNAMODB_TABLE_NAME";

        private const string PartitionKeyAttribute = "NormalizedAddress";
        private const string SortKeyAttribute = "GeocodeCache";
        private const string SortKeyValue = "CACHE_GEOCODE";
        private const string HumanReadableAddressAttribute = "HumanReadableAddress";
        private const string GoogleResponseAttribute = "GoogleResponse";
        private const string LastFetchedDateAttribute = "LastFetchedDate";
        private const string ExpiresAtAttribute = "ExpiresAt";

        private static readonly TimeSpan CacheLifetime = TimeSpan.FromDays(30);

        private readonly IAmazonDynamoDB _dynamoDb;
        private readonly HttpClient _httpClient;
        private readonly ILogger<Function> _logger;

        /// <summary>
        /// Default constructor used by the AWS Lambda runtime.
        /// Wires real implementations; a second constructor is provided for testing / DI scenarios.
        /// </summary>
        public Function()
            : this(new AmazonDynamoDBClient(), new HttpClient(), NullLogger<Function>.Instance)
        {
        }

        /// <summary>
        /// Constructor used to inject collaborators (unit tests, DI containers, etc.).
        /// </summary>
        public Function(IAmazonDynamoDB dynamoDb, HttpClient httpClient, ILogger<Function> logger)
        {
            _dynamoDb = dynamoDb ?? throw new ArgumentNullException(nameof(dynamoDb));
            _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        /// <summary>
        /// Lambda entry point. Receives an API Gateway proxy request, validates the address
        /// query string parameter, and returns the Google Geocoding response (cached in DynamoDB
        /// for up to 30 days).
        /// </summary>
        /// <param name="request">API Gateway proxy request.</param>
        /// <param name="context">Lambda execution context.</param>
        public async Task<APIGatewayProxyResponse> FunctionHandler(APIGatewayProxyRequest request, ILambdaContext context)
        {
            
            if (!TryGetAddress(request, out var humanReadableAddress))
            {
                _logger.LogWarning("Request received without a valid '{Parameter}' query string parameter.", AddressQueryParameterName);
                return BuildResponse(
                    HttpStatusCode.BadRequest,
                    new { message = $"The '{AddressQueryParameterName}' query string parameter is required." });
            }

            _logger.LogInformation("Processing address: {Address}", humanReadableAddress);

            try
            {
                var normalizedAddress = NormalizeAddress(humanReadableAddress);

                var cachedGeocode = await TryGetCachedGeocodeAsync(normalizedAddress);
                if (cachedGeocode is not null && IsFresh(cachedGeocode.LastFetchedDate))
                {
                    _logger.LogInformation(
                        "Cache hit for address: {Address} (LastFetchedDate: {LastFetchedDate:o})",
                        humanReadableAddress,
                        cachedGeocode.LastFetchedDate);

                    return BuildResponse(HttpStatusCode.OK, cachedGeocode.GoogleResponse, isAlreadyJson: true);
                }

                _logger.LogInformation(
                    cachedGeocode is null
                        ? "Cache miss for address: {Address}. Calling Google Geocoding API."
                        : "Cache stale for address: {Address}. Calling Google Geocoding API.",
                    humanReadableAddress);

                var googleGeoApiResponse = await CallGoogleGeoApiAsync(humanReadableAddress);

                await SaveCachedGeocodeAsync(normalizedAddress, humanReadableAddress, googleGeoApiResponse);

                _logger.LogInformation("Function execution completed for address: {Address}", humanReadableAddress);
                return BuildResponse(HttpStatusCode.OK, googleGeoApiResponse, isAlreadyJson: true);
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogError(ex, "Configuration error while processing address: {Address}", humanReadableAddress);
                return BuildResponse( HttpStatusCode.InternalServerError, new { message = "Service is not configured correctly." });
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "Upstream geocoding call failed for address: {Address}", humanReadableAddress);
                return BuildResponse(HttpStatusCode.BadGateway, new { message = "Failed to retrieve geocoding information from the upstream provider." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error while processing address: {Address}", humanReadableAddress);
                return BuildResponse( HttpStatusCode.InternalServerError, new { message = "An unexpected error occurred." });
            }
        }

        /// <summary>
        /// Validates the API Gateway request and extracts the trimmed <c>address</c> query string parameter.
        /// </summary>
        private static bool TryGetAddress(APIGatewayProxyRequest request, out string address)
        {
            address = string.Empty;

            if (request?.QueryStringParameters is null)
            {
                return false;
            }

            if (!request.QueryStringParameters.TryGetValue(AddressQueryParameterName, out var rawValue)
                || string.IsNullOrWhiteSpace(rawValue))
            {
                return false;
            }

            address = rawValue.Trim();
            return true;
        }

        /// <summary>
        /// Calls the Google Geocoding API for the supplied address and returns the raw JSON response body.
        /// The API key is resolved from the <c>GOOGLE_GEO_API_KEY</c> environment variable so it is never hard-coded.
        /// </summary>
        private async Task<string> CallGoogleGeoApiAsync(string humanReadableAddress)
        {
            var googleGeoApiKey = Environment.GetEnvironmentVariable(GoogleGeoApiKeyEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(googleGeoApiKey))
            {
                throw new InvalidOperationException(
                    $"Google Geo API key is missing. Set {GoogleGeoApiKeyEnvironmentVariable}.");
            }

            var encodedAddress = Uri.EscapeDataString(humanReadableAddress);
            var googleGeoApiUrl =
                $"https://geocode.googleapis.com/v4/geocode/address/{encodedAddress}?key={Uri.EscapeDataString(googleGeoApiKey)}";

            var googleGeoApiResponse = await _httpClient.GetAsync(googleGeoApiUrl);
            var responseBody = await googleGeoApiResponse.Content.ReadAsStringAsync();

            if (!googleGeoApiResponse.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"Google Geo API call failed with status code {(int)googleGeoApiResponse.StatusCode}: {responseBody}");
            }

            return responseBody;
        }

        /// <summary>
        /// Normalizes a raw human-readable address so it can be used as a stable DynamoDB partition key:
        /// converts to lower case (invariant culture), trims leading/trailing whitespace, and removes
        /// internal spaces. Example: "70 Vanderbilt Ave, New York, NY 10017" → "70vanderbiltave,newyork,ny10017".
        /// </summary>
        private static string NormalizeAddress(string rawAddress)
        {
            if (string.IsNullOrWhiteSpace(rawAddress))
            {
                return string.Empty;
            }

            return rawAddress
                .Trim()
                .ToLowerInvariant()
                .Replace(" ", string.Empty);
        }

        /// <summary>
        /// Resolves the DynamoDB table name from the <c>DYNAMODB_TABLE_NAME</c> environment variable
        /// so the table is configurable per environment and never hard-coded.
        /// </summary>
        private static string ResolveTableName()
        {
            var tableName = Environment.GetEnvironmentVariable(DynamoDbTableNameEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(tableName))
            {
                throw new InvalidOperationException(
                    $"DynamoDB table name is missing. Set {DynamoDbTableNameEnvironmentVariable}.");
            }

            return tableName;
        }

        /// <summary>
        /// Attempts to fetch a cached geocode item for the normalized address. Returns <c>null</c> when
        /// no item exists or when the cached item is missing required attributes.
        /// </summary>
        private async Task<CachedGeocode?> TryGetCachedGeocodeAsync(string normalizedAddress)
        {
            var request = new GetItemRequest
            {
                TableName = ResolveTableName(),
                Key = new Dictionary<string, AttributeValue>
                {
                    [PartitionKeyAttribute] = new AttributeValue { S = normalizedAddress },
                    [SortKeyAttribute] = new AttributeValue { S = SortKeyValue }
                },
                ConsistentRead = false
            };

            var response = await _dynamoDb.GetItemAsync(request);
            if (response.Item is null || response.Item.Count == 0)
            {
                return null;
            }

            if (!response.Item.TryGetValue(GoogleResponseAttribute, out var googleResponseValue)
                || string.IsNullOrEmpty(googleResponseValue.S))
            {
                _logger.LogWarning(
                    "Cached item for {NormalizedAddress} is missing the {Attribute} attribute.",
                    normalizedAddress,
                    GoogleResponseAttribute);
                return null;
            }

            if (!response.Item.TryGetValue(LastFetchedDateAttribute, out var lastFetchedValue)
                || !DateTimeOffset.TryParse(
                    lastFetchedValue.S,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var lastFetchedDate))
            {
                _logger.LogWarning(
                    "Cached item for {NormalizedAddress} has an invalid {Attribute} value: {Value}.",
                    normalizedAddress,
                    LastFetchedDateAttribute,
                    lastFetchedValue?.S);
                return null;
            }

            return new CachedGeocode(googleResponseValue.S, lastFetchedDate);
        }

        /// <summary>
        /// Persists the geocoding response to DynamoDB. Overwrites any existing item for the same
        /// (PK, SK) so the cache always reflects the most recent successful Google response.
        /// </summary>
        private async Task SaveCachedGeocodeAsync(
            string normalizedAddress,
            string humanReadableAddress,
            string googleGeoApiResponse)
        {
            var now = DateTimeOffset.UtcNow;
            var expiresAt = now.Add(CacheLifetime).ToUnixTimeSeconds();

            var request = new PutItemRequest
            {
                TableName = ResolveTableName(),
                Item = new Dictionary<string, AttributeValue>
                {
                    [PartitionKeyAttribute] = new AttributeValue { S = normalizedAddress },
                    [SortKeyAttribute] = new AttributeValue { S = SortKeyValue },
                    [HumanReadableAddressAttribute] = new AttributeValue { S = humanReadableAddress },
                    [GoogleResponseAttribute] = new AttributeValue { S = googleGeoApiResponse },
                    [LastFetchedDateAttribute] = new AttributeValue { S = now.ToString("O", CultureInfo.InvariantCulture) },
                    [ExpiresAtAttribute] = new AttributeValue { N = expiresAt.ToString(CultureInfo.InvariantCulture) }
                }
            };

            await _dynamoDb.PutItemAsync(request);

            _logger.LogInformation(
                "Cached geocoding response for {Address} (NormalizedAddress: {NormalizedAddress}).",
                humanReadableAddress,
                normalizedAddress);
        }

        /// <summary>
        /// Returns true when the cached item is younger than the configured cache lifetime (30 days).
        /// Application-level freshness is the source of truth; DynamoDB TTL (<c>ExpiresAt</c>) is only
        /// used for opportunistic cleanup of stale rows.
        /// </summary>
        private static bool IsFresh(DateTimeOffset lastFetchedDate)
        {
            return DateTimeOffset.UtcNow - lastFetchedDate < CacheLifetime;
        }

        private sealed record CachedGeocode(string GoogleResponse, DateTimeOffset LastFetchedDate);

        /// <summary>
        /// Builds a JSON API Gateway proxy response. When <paramref name="isAlreadyJson"/> is true the
        /// body is forwarded as-is (used for upstream JSON pass-through such as the Google response).
        /// </summary>
        private static APIGatewayProxyResponse BuildResponse(HttpStatusCode statusCode, object body, bool isAlreadyJson = false)
        {
            return new APIGatewayProxyResponse
            {
                StatusCode = (int)statusCode,
                Body = isAlreadyJson ? (string)body : JsonSerializer.Serialize(body),
                Headers = new Dictionary<string, string>
                {
                    { "Content-Type", "application/json" }
                }
            };
        }
    }
}
