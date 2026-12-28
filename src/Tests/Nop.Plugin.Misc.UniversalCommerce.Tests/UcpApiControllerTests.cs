using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using Nop.Core;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Directory;
using Nop.Core.Domain.Discounts;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Seo;
using Nop.Core.Domain.Stores;
using Nop.Plugin.Misc.UniversalCommerce.Controllers;
using Nop.Plugin.Misc.UniversalCommerce.Domain;
using Nop.Plugin.Misc.UniversalCommerce.Infrastructure;
using Nop.Plugin.Misc.UniversalCommerce.Models;
using Nop.Services.Catalog;
using Nop.Services.Common;
using Nop.Services.Configuration;
using Nop.Services.Customers;
using Nop.Services.Directory;
using Nop.Services.Logging;
using Nop.Services.Messages;
using Nop.Services.Orders;
using Nop.Services.Security;
using Nop.Services.Tax;
using Xunit;

namespace Nop.Plugin.Misc.UniversalCommerce.Tests
{
    public class UcpApiControllerTests
    {
        private readonly Mock<IProductService> _productServiceMock;
        private readonly Mock<IProductAttributeService> _productAttributeServiceMock;
        private readonly Mock<IProductAttributeParser> _productAttributeParserMock;
        private readonly Mock<ICustomerService> _customerServiceMock;
        private readonly Mock<IShoppingCartService> _shoppingCartServiceMock;
        private readonly Mock<IOrderTotalCalculationService> _orderTotalCalculationServiceMock;
        private readonly Mock<ITaxService> _taxServiceMock;
        private readonly Mock<ICurrencyService> _currencyServiceMock;
        private readonly CurrencySettings _currencySettings;
        private readonly Mock<IGenericAttributeService> _genericAttributeServiceMock;
        private readonly Mock<IStoreContext> _storeContextMock;
        private readonly Mock<IWorkContext> _workContextMock;
        private readonly SeoSettings _seoSettings;
        private readonly Mock<IUcpPlatformVersionResolver> _platformVersionResolverMock;
        private readonly Mock<IEncryptionService> _encryptionServiceMock;
        private readonly Mock<ILogger> _loggerMock;
        private readonly UcpSettings _ucpSettings;
        private readonly UcpApiController _controller;

        public UcpApiControllerTests()
        {
            _productServiceMock = new Mock<IProductService>();
            _productAttributeServiceMock = new Mock<IProductAttributeService>();
            _productAttributeParserMock = new Mock<IProductAttributeParser>();
            _customerServiceMock = new Mock<ICustomerService>();
            _shoppingCartServiceMock = new Mock<IShoppingCartService>();
            _orderTotalCalculationServiceMock = new Mock<IOrderTotalCalculationService>();
            _taxServiceMock = new Mock<ITaxService>();
            _currencyServiceMock = new Mock<ICurrencyService>();
            _currencySettings = new CurrencySettings { PrimaryStoreCurrencyId = 1 };
            _genericAttributeServiceMock = new Mock<IGenericAttributeService>();
            _storeContextMock = new Mock<IStoreContext>();
            _workContextMock = new Mock<IWorkContext>();
            _seoSettings = new SeoSettings { WwwRequirement = WwwRequirement.WithWww };
            _platformVersionResolverMock = new Mock<IUcpPlatformVersionResolver>();
            _encryptionServiceMock = new Mock<IEncryptionService>();
            _loggerMock = new Mock<ILogger>();
            _ucpSettings = new UcpSettings
            {
                Enabled = true,
                ProtocolVersion = UcpSettings.DefaultProtocolVersion,
                CartExpirationHours = 24
            };

            _storeContextMock.Setup(x => x.GetCurrentStoreAsync()).ReturnsAsync(new Store
            {
                Id = 1,
                Name = "Rose Cottage Croft",
                Url = "https://rosecottagecroft.co.uk/",
                SslEnabled = true
            });

            _currencyServiceMock.Setup(x => x.GetCurrencyByIdAsync(1)).ReturnsAsync(new Currency
            {
                Id = 1,
                CurrencyCode = "GBP"
            });

            _taxServiceMock
                .Setup(x => x.GetProductPriceAsync(It.IsAny<Product>(), It.IsAny<decimal>(), true, It.IsAny<Customer>()))
                .ReturnsAsync((Product _, decimal price, bool _, Customer _) => (price, 20m));

            _orderTotalCalculationServiceMock
                .Setup(x => x.GetShoppingCartSubTotalAsync(It.IsAny<IList<ShoppingCartItem>>(), true))
                .ReturnsAsync((0m, new List<Discount>(), 0m, 0m, new SortedDictionary<decimal, decimal>()));

            _controller = new UcpApiController(
                _productServiceMock.Object,
                _productAttributeServiceMock.Object,
                _productAttributeParserMock.Object,
                _customerServiceMock.Object,
                _shoppingCartServiceMock.Object,
                _orderTotalCalculationServiceMock.Object,
                _taxServiceMock.Object,
                _currencyServiceMock.Object,
                _currencySettings,
                _genericAttributeServiceMock.Object,
                _storeContextMock.Object,
                _workContextMock.Object,
                _seoSettings,
                _platformVersionResolverMock.Object,
                _encryptionServiceMock.Object,
                _loggerMock.Object,
                _ucpSettings);

            _controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            };
        }

        [Fact]
        public async Task GetManifest_ReturnsCartOnlyProfile_WithCanonicalWwwHostAndOfficialSchema()
        {
            _ucpSettings.ManifestLastModifiedUtc = new DateTime(2026, 12, 21, 19, 0, 0, DateTimeKind.Utc);

            var result = await _controller.GetManifest() as ContentResult;

            Assert.NotNull(result);
            Assert.Equal("application/json; charset=utf-8", result!.ContentType);
            var manifest = JObject.Parse(result.Content!);
            Assert.NotNull(manifest["ucp"]);
            Assert.Null(manifest["signing_keys"]);
            Assert.Null(manifest["keys"]);

            var ucp = (JObject)manifest["ucp"]!;
            Assert.Equal("2026-08-25", ucp["version"]!.Value<string>());
            Assert.NotNull(ucp["supported_versions"]);
            Assert.Equal(
                "https://www.rosecottagecroft.co.uk/.well-known/ucp/2026-04-08",
                ucp["supported_versions"]!["2026-04-08"]!.Value<string>());
            Assert.NotNull(ucp["payment_handlers"]);
            Assert.Empty((JObject)ucp["payment_handlers"]!);

            var shoppingServices = (JArray)ucp["services"]!["dev.ucp.shopping"]!;
            var shopping = (JObject)Assert.Single(shoppingServices);
            Assert.Equal("rest", shopping["transport"]!.Value<string>());
            Assert.Equal("https://www.rosecottagecroft.co.uk/api/ucp/v1", shopping["endpoint"]!.Value<string>());
            Assert.Equal("https://ucp.dev/2026-08-25/services/shopping/rest.openapi.json", shopping["schema"]!.Value<string>());

            var capabilities = (JObject)ucp["capabilities"]!;
            Assert.Single(capabilities);
            Assert.NotNull(capabilities["dev.ucp.shopping.cart"]);
            Assert.Null(capabilities["dev.ucp.shopping.checkout"]);
            Assert.Null(capabilities["dev.ucp.shopping.catalog_search"]);
            Assert.Null(capabilities["dev.ucp.shopping.order_management"]);

            var cartCaps = (JArray)capabilities["dev.ucp.shopping.cart"]!;
            var cartCap = (JObject)Assert.Single(cartCaps);
            Assert.Equal("https://ucp.dev/2026-08-25/specification/shopping/cart", cartCap["spec"]!.Value<string>());
            Assert.Equal("https://ucp.dev/2026-08-25/schemas/shopping/cart.json", cartCap["schema"]!.Value<string>());

            Assert.Equal("*", _controller.Response.Headers["Access-Control-Allow-Origin"]);
            Assert.Equal("public, max-age=3600", _controller.Response.Headers["Cache-Control"]);
            var etag = _controller.Response.Headers["ETag"].ToString();
            Assert.StartsWith("\"", etag);
            Assert.EndsWith("\"", etag);
            Assert.Equal("Mon, 21 Dec 2026 19:00:00 GMT", _controller.Response.Headers["Last-Modified"].ToString());
        }

        [Fact]
        public async Task GetManifest_Returns304NotModified_WhenIfNoneMatchOrIfModifiedSinceMatches()
        {
            _ucpSettings.ManifestLastModifiedUtc = new DateTime(2026, 12, 21, 19, 0, 0, DateTimeKind.Utc);

            var first = await _controller.GetManifest() as ContentResult;
            Assert.NotNull(first);
            var etag = _controller.Response.Headers["ETag"].ToString();

            // Exact If-None-Match match -> 304
            _controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
            _controller.HttpContext.Request.Headers["If-None-Match"] = etag;
            var second = await _controller.GetManifest() as StatusCodeResult;
            Assert.NotNull(second);
            Assert.Equal(StatusCodes.Status304NotModified, second!.StatusCode);

            // Weak ETag If-None-Match match -> 304
            _controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
            _controller.HttpContext.Request.Headers["If-None-Match"] = $"W/{etag}";
            var third = await _controller.GetManifest() as StatusCodeResult;
            Assert.NotNull(third);
            Assert.Equal(StatusCodes.Status304NotModified, third!.StatusCode);

            // If-Modified-Since match -> 304
            _controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
            _controller.HttpContext.Request.Headers["If-Modified-Since"] = "Mon, 21 Dec 2026 19:00:00 GMT";
            var fourth = await _controller.GetManifest() as StatusCodeResult;
            Assert.NotNull(fourth);
            Assert.Equal(StatusCodes.Status304NotModified, fourth!.StatusCode);
        }

        [Fact]
        public void GetManifest_SupportsBothGetAndHead()
        {
            var method = typeof(UcpApiController).GetMethod(nameof(UcpApiController.GetManifest));
            Assert.NotNull(method);
            Assert.Single(method!.GetCustomAttributes(typeof(HttpGetAttribute), true));
            Assert.Single(method.GetCustomAttributes(typeof(HttpHeadAttribute), true));
        }

        [Fact]
        public async Task GetManifest_IncludesTopLevelKeys_WhenValidPublicJwkConfigured()
        {
            _ucpSettings.PublicSigningKeysJson = """[{"kty":"EC","crv":"P-256","kid":"rcc-2026-01","use":"sig","alg":"ES256","x":"f83OJ3D2xF1Bg8vub9tLe1gHMzV76e8Tus9uPHvRVEU","y":"x_FEzRu9m36HLN_tue659LNpXW6pCyStikYjKIWI5a0"}]""";

            var result = await _controller.GetManifest() as ContentResult;

            Assert.NotNull(result);
            var manifest = JObject.Parse(result!.Content!);
            Assert.NotNull(manifest["keys"]);
            Assert.Null(manifest["signing_keys"]);
            var keys = (JArray)manifest["keys"]!;
            var key = (JObject)Assert.Single(keys);
            Assert.Equal("rcc-2026-01", key["kid"]!.Value<string>());
            Assert.Equal("EC", key["kty"]!.Value<string>());
        }

        [Fact]
        public async Task GetManifest_OmitsKeys_WhenPrivateKeyParameterPresentOrJsonInvalid()
        {
            // Must reject any JWK containing private key parameter "d"
            _ucpSettings.PublicSigningKeysJson = """[{"kty":"EC","crv":"P-256","kid":"leaked","x":"abc","y":"def","d":"PRIVATE_SECRET"}]""";
            var resultWithPrivate = await _controller.GetManifest() as ContentResult;
            var manifestWithPrivate = JObject.Parse(resultWithPrivate!.Content!);
            Assert.Null(manifestWithPrivate["keys"]);

            _ucpSettings.PublicSigningKeysJson = "not-valid-json";
            var resultInvalid = await _controller.GetManifest() as ContentResult;
            var manifestInvalid = JObject.Parse(resultInvalid!.Content!);
            Assert.Null(manifestInvalid["keys"]);
        }

        [Fact]
        public void GenerateEcP256KeyPair_ProducesValidPublicJwkAndMatchingPrivatePem()
        {
            var generated = UcpSigningKeyGenerator.GenerateEcP256KeyPair();

            Assert.StartsWith("rcc-es256-", generated.KeyId);
            Assert.Contains("BEGIN PRIVATE KEY", generated.PrivateKeyPkcs8Pem);

            var parsedKeys = UcpApiController.TryParsePublicKeys(generated.PublicKeysJwkJson);
            Assert.NotNull(parsedKeys);
            var jwk = Assert.Single(parsedKeys!);
            Assert.Equal("EC", jwk["kty"]);
            Assert.Equal("P-256", jwk["crv"]);
            Assert.Equal("ES256", jwk["alg"]);
            Assert.Equal("sig", jwk["use"]);
            Assert.Equal(generated.KeyId, jwk["kid"]);
            Assert.False(jwk.ContainsKey("d"));

            // Verify private PEM actually signs data verifiable by the published JWK public coordinates
            static byte[] Base64UrlDecode(string s)
            {
                var padded = s.Replace('-', '+').Replace('_', '/');
                padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
                return Convert.FromBase64String(padded);
            }

            var payload = Encoding.UTF8.GetBytes("ucp-signature-verification-test");
            using var signer = ECDsa.Create();
            signer.ImportFromPem(generated.PrivateKeyPkcs8Pem);
            var sig = signer.SignData(payload, HashAlgorithmName.SHA256);

            using var verifier = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint
                {
                    X = Base64UrlDecode(jwk["x"].ToString()!),
                    Y = Base64UrlDecode(jwk["y"].ToString()!)
                }
            });
            Assert.True(verifier.VerifyData(payload, sig, HashAlgorithmName.SHA256));
        }

        [Fact]
        public async Task AdminGenerateSigningKey_EncryptsPrivateKeyAndPublishesPublicJwk()
        {
            var settingServiceMock = new Mock<ISettingService>();
            var notificationServiceMock = new Mock<INotificationService>();
            var encryptionServiceMock = new Mock<IEncryptionService>();
            encryptionServiceMock
                .Setup(x => x.EncryptText(It.IsAny<string>(), string.Empty))
                .Returns<string, string>((plain, _) => $"ENC::{plain.Length}");

            var settings = new UcpSettings();
            var adminController = new UcpAdminController(
                settingServiceMock.Object,
                notificationServiceMock.Object,
                encryptionServiceMock.Object,
                settings);

            var result = await adminController.GenerateSigningKey() as RedirectToActionResult;

            Assert.NotNull(result);
            Assert.Equal(nameof(UcpAdminController.Configure), result!.ActionName);
            Assert.False(string.IsNullOrWhiteSpace(settings.ActiveSigningKeyId));
            Assert.StartsWith("ENC::", settings.EncryptedSigningPrivateKeyPem);
            Assert.NotNull(UcpApiController.TryParsePublicKeys(settings.PublicSigningKeysJson));
            Assert.NotNull(settings.ManifestLastModifiedUtc);
            settingServiceMock.Verify(x => x.SaveSettingAsync(settings, 0), Times.Once);
        }

        [Fact]
        public async Task GetVersionedManifest_Returns20260408LeafProfile_WithVersionPinnedEndpointAndSigningKeys()
        {
            _ucpSettings.PublicSigningKeysJson = """[{"kty":"EC","crv":"P-256","kid":"rcc-2026-01","use":"sig","alg":"ES256","x":"f83OJ3D2xF1Bg8vub9tLe1gHMzV76e8Tus9uPHvRVEU","y":"x_FEzRu9m36HLN_tue659LNpXW6pCyStikYjKIWI5a0"}]""";
            _ucpSettings.ManifestLastModifiedUtc = new DateTime(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

            var result = await _controller.GetVersionedManifest("2026-04-08") as ContentResult;

            Assert.NotNull(result);
            var manifest = JObject.Parse(result!.Content!);
            var ucp = (JObject)manifest["ucp"]!;

            Assert.Equal("2026-04-08", ucp["version"]!.Value<string>());
            Assert.Null(ucp["supported_versions"]);

            var shopping = (JObject)Assert.Single((JArray)ucp["services"]!["dev.ucp.shopping"]!);
            Assert.Equal("2026-04-08", shopping["version"]!.Value<string>());
            Assert.Equal("https://www.rosecottagecroft.co.uk/api/ucp/2026-04-08", shopping["endpoint"]!.Value<string>());
            Assert.Equal("https://ucp.dev/2026-04-08/services/shopping/rest.openapi.json", shopping["schema"]!.Value<string>());

            var cartCap = (JObject)Assert.Single((JArray)ucp["capabilities"]!["dev.ucp.shopping.cart"]!);
            Assert.Equal("2026-04-08", cartCap["version"]!.Value<string>());
            Assert.Equal("https://ucp.dev/2026-04-08/specification/cart", cartCap["spec"]!.Value<string>());
            Assert.Equal("https://ucp.dev/2026-04-08/schemas/shopping/cart.json", cartCap["schema"]!.Value<string>());

            // 2026-04-08 uses top-level "signing_keys"
            Assert.NotNull(manifest["signing_keys"]);
            Assert.Null(manifest["keys"]);
            Assert.False(string.IsNullOrEmpty(_controller.Response.Headers["ETag"]));
        }

        [Fact]
        public async Task GetVersionedManifest_Returns404VersionUnsupported_ForUnknownVersion()
        {
            var result = await _controller.GetVersionedManifest("2026-01-11") as ObjectResult;

            Assert.NotNull(result);
            Assert.Equal(StatusCodes.Status404NotFound, result!.StatusCode);
            var error = Assert.IsType<UcpErrorResponse>(result.Value);
            Assert.Equal("version_unsupported", error.Messages.Single().Code);
        }

        [Fact]
        public async Task CreateCart_EchoesNegotiated20260408Version_WhenUcpAgentHeaderDeclares20260408()
        {
            var cartGuid = Guid.NewGuid();
            var cartCustomer = new Customer { Id = 44, CustomerGuid = cartGuid };
            var product = new Product { Id = 101, Sku = "SKU-1", Name = "Soap", Price = 5.00m, Published = true, ManageInventoryMethodId = (int)ManageInventoryMethod.DontManageStock };

            _controller.HttpContext.Request.Path = "/api/ucp/v1/carts";
            _controller.HttpContext.Request.Headers["UCP-Agent"] = "profile=\"https://shopping.google.com/.well-known/ucp\"";
            _platformVersionResolverMock
                .Setup(x => x.ResolvePlatformVersionAsync("profile=\"https://shopping.google.com/.well-known/ucp\"", default))
                .ReturnsAsync("2026-04-08");

            _productServiceMock.Setup(x => x.GetProductBySkuAsync("SKU-1")).ReturnsAsync(product);
            _productServiceMock.Setup(x => x.GetProductByIdAsync(101)).ReturnsAsync(product);
            _customerServiceMock.Setup(x => x.InsertGuestCustomerAsync()).ReturnsAsync(cartCustomer);
            _shoppingCartServiceMock
                .Setup(x => x.AddToCartAsync(cartCustomer, product, ShoppingCartType.ShoppingCart, 1, null, 0m, null, null, 1, true, null))
                .ReturnsAsync(new List<string>());
            _shoppingCartServiceMock
                .Setup(x => x.GetShoppingCartAsync(cartCustomer, ShoppingCartType.ShoppingCart, 1, null, null, null))
                .ReturnsAsync(new List<ShoppingCartItem> { new() { Id = 1, ProductId = 101, Quantity = 1 } });

            var request = new UcpCartRequest
            {
                LineItems = new List<UcpCartLineItemInput> { new() { Item = new UcpCartItemInput { Id = "SKU-1" }, Quantity = 1 } }
            };

            var result = await _controller.CreateCart(request) as ObjectResult;

            Assert.NotNull(result);
            Assert.Equal(StatusCodes.Status201Created, result!.StatusCode);
            var cart = Assert.IsType<UcpCartResponse>(result.Value);
            Assert.Equal("2026-04-08", cart.Ucp.Version);
            Assert.Equal("2026-04-08", cart.Ucp.Capabilities!["dev.ucp.shopping.cart"].Single().Version);
        }

        [Fact]
        public async Task CreateCart_Pins20260408VersionAndLocation_WhenCalledOnVersionedRoute()
        {
            var cartGuid = Guid.NewGuid();
            var cartCustomer = new Customer { Id = 45, CustomerGuid = cartGuid };
            var product = new Product { Id = 101, Sku = "SKU-1", Name = "Soap", Price = 5.00m, Published = true, ManageInventoryMethodId = (int)ManageInventoryMethod.DontManageStock };

            _controller.HttpContext.Request.Path = "/api/ucp/2026-04-08/carts";
            _productServiceMock.Setup(x => x.GetProductBySkuAsync("SKU-1")).ReturnsAsync(product);
            _productServiceMock.Setup(x => x.GetProductByIdAsync(101)).ReturnsAsync(product);
            _customerServiceMock.Setup(x => x.InsertGuestCustomerAsync()).ReturnsAsync(cartCustomer);
            _shoppingCartServiceMock
                .Setup(x => x.AddToCartAsync(cartCustomer, product, ShoppingCartType.ShoppingCart, 1, null, 0m, null, null, 1, true, null))
                .ReturnsAsync(new List<string>());
            _shoppingCartServiceMock
                .Setup(x => x.GetShoppingCartAsync(cartCustomer, ShoppingCartType.ShoppingCart, 1, null, null, null))
                .ReturnsAsync(new List<ShoppingCartItem> { new() { Id = 1, ProductId = 101, Quantity = 1 } });

            var request = new UcpCartRequest
            {
                LineItems = new List<UcpCartLineItemInput> { new() { Item = new UcpCartItemInput { Id = "SKU-1" }, Quantity = 1 } }
            };

            var result = await _controller.CreateCart(request) as ObjectResult;

            Assert.NotNull(result);
            Assert.Equal(StatusCodes.Status201Created, result!.StatusCode);
            var cart = Assert.IsType<UcpCartResponse>(result.Value);
            Assert.Equal("2026-04-08", cart.Ucp.Version);
            Assert.Equal($"https://www.rosecottagecroft.co.uk/api/ucp/2026-04-08/carts/cart_{cartGuid:N}", _controller.Response.Headers["Location"]);
            _platformVersionResolverMock.Verify(x => x.ResolvePlatformVersionAsync(It.IsAny<string>(), default), Times.Never);
        }

        [Fact]
        public async Task CreateCart_Returns422VersionUnsupported_WhenPlatformVersionOlderThan20260408()
        {
            _controller.HttpContext.Request.Path = "/api/ucp/v1/carts";
            _controller.HttpContext.Request.Headers["UCP-Agent"] = "profile=\"https://legacy.example/profile.json\"";
            _platformVersionResolverMock
                .Setup(x => x.ResolvePlatformVersionAsync("profile=\"https://legacy.example/profile.json\"", default))
                .ReturnsAsync("2026-01-11");

            var request = new UcpCartRequest
            {
                LineItems = new List<UcpCartLineItemInput> { new() { Item = new UcpCartItemInput { Id = "SKU-1" }, Quantity = 1 } }
            };

            var result = await _controller.CreateCart(request) as ObjectResult;

            Assert.NotNull(result);
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, result!.StatusCode);
            var error = Assert.IsType<UcpErrorResponse>(result.Value);
            Assert.Equal("version_unsupported", error.Messages.Single().Code);
        }

        [Fact]
        public void UcpPlatformVersionResolver_ExtractsProfileUrlFromRfc8941Header()
        {
            Assert.Equal(
                "https://agent.example/profiles/2026-04-08/shopping.json",
                UcpPlatformVersionResolver.ExtractProfileUrl("profile=\"https://agent.example/profiles/2026-04-08/shopping.json\""));
            Assert.Equal(
                "https://agent.example/ucp.json",
                UcpPlatformVersionResolver.ExtractProfileUrl("agent=\"google\", profile=\"https://agent.example/ucp.json\""));
            Assert.Null(UcpPlatformVersionResolver.ExtractProfileUrl("invalid-header"));
        }

        [Fact]
        public async Task GetManifest_FallsBackToDefaultVersion_WhenLegacyVersionStored()
        {
            _ucpSettings.ProtocolVersion = "1.0";

            var result = await _controller.GetManifest() as ContentResult;

            Assert.NotNull(result);
            var manifest = JObject.Parse(result!.Content!);
            Assert.Equal(UcpSettings.DefaultProtocolVersion, manifest["ucp"]!["version"]!.Value<string>());
        }

        [Fact]
        public async Task GetManifest_ReturnsUcpError404_WhenDisabled()
        {
            _ucpSettings.Enabled = false;

            var result = await _controller.GetManifest() as ObjectResult;

            Assert.NotNull(result);
            Assert.Equal(StatusCodes.Status404NotFound, result!.StatusCode);
            var error = Assert.IsType<UcpErrorResponse>(result.Value);
            Assert.Equal("error", error.Ucp.Status);
            Assert.Equal("not_found", error.Messages.Single().Code);
        }

        [Fact]
        public async Task CreateCart_Returns201WithSpecShapedPayload_InGbpMinorUnits()
        {
            var cartGuid = Guid.NewGuid();
            var cartCustomer = new Customer { Id = 42, CustomerGuid = cartGuid };
            var product = new Product
            {
                Id = 101,
                Sku = "ROSE-JAM-01",
                Name = "Rose Petal Jam",
                Price = 6.50m,
                Published = true,
                ManageInventoryMethodId = (int)ManageInventoryMethod.ManageStock,
                StockQuantity = 10
            };

            _controller.HttpContext.Request.Headers["Request-Id"] = "req-123";
            _productServiceMock.Setup(x => x.GetProductBySkuAsync("ROSE-JAM-01")).ReturnsAsync(product);
            _productServiceMock.Setup(x => x.GetProductByIdAsync(101)).ReturnsAsync(product);
            _customerServiceMock.Setup(x => x.InsertGuestCustomerAsync()).ReturnsAsync(cartCustomer);
            _shoppingCartServiceMock
                .Setup(x => x.AddToCartAsync(cartCustomer, product, ShoppingCartType.ShoppingCart, 1, null, 0m, null, null, 2, true, null))
                .ReturnsAsync(new List<string>());
            _shoppingCartServiceMock
                .Setup(x => x.GetShoppingCartAsync(cartCustomer, ShoppingCartType.ShoppingCart, 1, null, null, null))
                .ReturnsAsync(new List<ShoppingCartItem>
                {
                    new() { Id = 1, ProductId = 101, Quantity = 2, ShoppingCartType = ShoppingCartType.ShoppingCart }
                });

            var request = new UcpCartRequest
            {
                LineItems = new List<UcpCartLineItemInput>
                {
                    new()
                    {
                        Item = new UcpCartItemInput { Id = "ROSE-JAM-01" },
                        Quantity = 2
                    }
                }
            };

            var result = await _controller.CreateCart(request) as ObjectResult;

            Assert.NotNull(result);
            Assert.Equal(StatusCodes.Status201Created, result!.StatusCode);
            Assert.Equal("req-123", _controller.Response.Headers["Request-Id"]);

            var cart = Assert.IsType<UcpCartResponse>(result.Value);
            var expectedCartId = $"cart_{cartGuid:N}";
            Assert.Equal(expectedCartId, cart.Id);
            Assert.Equal("2026-08-25", cart.Ucp.Version);
            Assert.Equal("GBP", cart.Currency);
            Assert.Equal($"https://www.rosecottagecroft.co.uk/ucp/cart/{expectedCartId}", cart.ContinueUrl);
            Assert.Equal($"https://www.rosecottagecroft.co.uk/api/ucp/v1/carts/{expectedCartId}", _controller.Response.Headers["Location"]);
            Assert.False(string.IsNullOrWhiteSpace(cart.ExpiresAt));

            var lineItem = Assert.Single(cart.LineItems);
            Assert.Equal("ROSE-JAM-01", lineItem.Item.Id);
            Assert.Equal("Rose Petal Jam", lineItem.Item.Title);
            Assert.Equal(650L, lineItem.Item.Price);
            Assert.Equal(2, lineItem.Quantity);
            Assert.Equal(1300L, lineItem.Totals.Single(t => t.Type == "subtotal").Amount);
            Assert.Equal(1300L, cart.Totals.Single(t => t.Type == "total").Amount);
        }

        [Fact]
        public async Task CreateCart_ResolvesAttributeCombinationSku_WithOverriddenPrice()
        {
            var cartGuid = Guid.NewGuid();
            var cartCustomer = new Customer { Id = 43, CustomerGuid = cartGuid };
            var product = new Product
            {
                Id = 202,
                Sku = "CANDLE-BASE",
                Name = "Beeswax Candle",
                Price = 10.00m,
                Published = true,
                ManageInventoryMethodId = (int)ManageInventoryMethod.ManageStockByAttributes
            };
            var combination = new ProductAttributeCombination
            {
                Id = 5,
                ProductId = 202,
                Sku = "CANDLE-LARGE",
                AttributesXml = "<Attributes><ProductAttribute ID=\"1\"><ProductAttributeValue><Value>2</Value></ProductAttributeValue></ProductAttribute></Attributes>",
                OverriddenPrice = 14.99m,
                StockQuantity = 5
            };

            _productServiceMock.Setup(x => x.GetProductBySkuAsync("CANDLE-LARGE")).ReturnsAsync((Product)null!);
            _productAttributeServiceMock.Setup(x => x.GetProductAttributeCombinationBySkuAsync("CANDLE-LARGE")).ReturnsAsync(combination);
            _productAttributeParserMock.Setup(x => x.FindProductAttributeCombinationAsync(product, combination.AttributesXml, true)).ReturnsAsync(combination);
            _productServiceMock.Setup(x => x.GetProductByIdAsync(202)).ReturnsAsync(product);
            _customerServiceMock.Setup(x => x.InsertGuestCustomerAsync()).ReturnsAsync(cartCustomer);
            _shoppingCartServiceMock
                .Setup(x => x.AddToCartAsync(cartCustomer, product, ShoppingCartType.ShoppingCart, 1, combination.AttributesXml, 0m, null, null, 1, true, null))
                .ReturnsAsync(new List<string>());
            _shoppingCartServiceMock
                .Setup(x => x.GetShoppingCartAsync(cartCustomer, ShoppingCartType.ShoppingCart, 1, null, null, null))
                .ReturnsAsync(new List<ShoppingCartItem>
                {
                    new() { Id = 2, ProductId = 202, Quantity = 1, AttributesXml = combination.AttributesXml, ShoppingCartType = ShoppingCartType.ShoppingCart }
                });

            var request = new UcpCartRequest
            {
                LineItems = new List<UcpCartLineItemInput>
                {
                    new() { Item = new UcpCartItemInput { Id = "CANDLE-LARGE" }, Quantity = 1 }
                }
            };

            var result = await _controller.CreateCart(request) as ObjectResult;

            Assert.NotNull(result);
            Assert.Equal(StatusCodes.Status201Created, result!.StatusCode);
            var cart = Assert.IsType<UcpCartResponse>(result.Value);
            var line = Assert.Single(cart.LineItems);
            Assert.Equal("CANDLE-LARGE", line.Item.Id);
            Assert.Equal(1499L, line.Item.Price);
        }

        [Fact]
        public async Task CreateCart_Returns400WithUcpErrorObject_WhenBodyIsNullOrEmpty()
        {
            var result = await _controller.CreateCart(null) as ObjectResult;

            Assert.NotNull(result);
            Assert.Equal(StatusCodes.Status400BadRequest, result!.StatusCode);
            var error = Assert.IsType<UcpErrorResponse>(result.Value);
            Assert.Equal("error", error.Ucp.Status);
            Assert.Equal("invalid_request", error.Messages.Single().Code);
            Assert.Equal("recoverable", error.Messages.Single().Severity);
            Assert.Equal("https://www.rosecottagecroft.co.uk/cart", error.ContinueUrl);
        }

        [Fact]
        public async Task CreateCart_Returns400WithUcpErrorObject_WhenQuantityInvalid()
        {
            var request = new UcpCartRequest
            {
                LineItems = new List<UcpCartLineItemInput>
                {
                    new() { Item = new UcpCartItemInput { Id = "SKU-1" }, Quantity = 0 }
                }
            };

            var result = await _controller.CreateCart(request) as ObjectResult;

            Assert.NotNull(result);
            Assert.Equal(StatusCodes.Status400BadRequest, result!.StatusCode);
            var error = Assert.IsType<UcpErrorResponse>(result.Value);
            Assert.Equal("$.line_items[0].quantity", error.Messages.Single().Path);
            Assert.Equal("invalid_request", error.Messages.Single().Code);
        }

        [Fact]
        public async Task CreateCart_Returns200WithUcpErrorEnvelope_WhenAllItemsOutOfStock()
        {
            var product = new Product
            {
                Id = 303,
                Sku = "SOLD-OUT",
                Name = "Sold Out Soap",
                Price = 5.00m,
                Published = true,
                ManageInventoryMethodId = (int)ManageInventoryMethod.ManageStock,
                BackorderModeId = (int)BackorderMode.NoBackorders,
                StockQuantity = 0
            };

            _productServiceMock.Setup(x => x.GetProductBySkuAsync("SOLD-OUT")).ReturnsAsync(product);

            var request = new UcpCartRequest
            {
                LineItems = new List<UcpCartLineItemInput>
                {
                    new() { Item = new UcpCartItemInput { Id = "SOLD-OUT" }, Quantity = 1 }
                }
            };

            var result = await _controller.CreateCart(request) as OkObjectResult;

            Assert.NotNull(result);
            var error = Assert.IsType<UcpErrorResponse>(result!.Value);
            Assert.Equal("error", error.Ucp.Status);
            Assert.Equal("out_of_stock", error.Messages.Single().Code);
            Assert.Equal("unrecoverable", error.Messages.Single().Severity);
            Assert.Equal("$.line_items[0]", error.Messages.Single().Path);
            Assert.Equal("https://www.rosecottagecroft.co.uk/", error.ContinueUrl);
        }

        [Fact]
        public async Task GetCart_Returns404UcpError_WhenCartNotFoundOrExpired()
        {
            var missingResult = await _controller.GetCart("cart_invalid") as ObjectResult;
            Assert.NotNull(missingResult);
            Assert.Equal(StatusCodes.Status404NotFound, missingResult!.StatusCode);
            Assert.Equal("not_found", Assert.IsType<UcpErrorResponse>(missingResult.Value).Messages.Single().Code);

            var expiredGuid = Guid.NewGuid();
            var expiredCustomer = new Customer { Id = 55, CustomerGuid = expiredGuid };
            _customerServiceMock.Setup(x => x.GetCustomerByGuidAsync(expiredGuid)).ReturnsAsync(expiredCustomer);
            _genericAttributeServiceMock
                .Setup(x => x.GetAttributeAsync<string>(expiredCustomer, "UcpCart.Status", 1, null!))
                .ReturnsAsync("active");
            _genericAttributeServiceMock
                .Setup(x => x.GetAttributeAsync<string>(expiredCustomer, "UcpCart.ExpiresAtUtc", 1, null!))
                .ReturnsAsync(DateTime.UtcNow.AddHours(-1).ToString("O", CultureInfo.InvariantCulture));

            var expiredResult = await _controller.GetCart($"cart_{expiredGuid:N}") as ObjectResult;
            Assert.NotNull(expiredResult);
            Assert.Equal(StatusCodes.Status404NotFound, expiredResult!.StatusCode);
            Assert.Equal("not_found", Assert.IsType<UcpErrorResponse>(expiredResult.Value).Messages.Single().Code);
        }

        [Fact]
        public async Task UpdateCart_ReplacesExistingItemsAndReturnsUpdatedTotals()
        {
            var cartGuid = Guid.NewGuid();
            var cartId = $"cart_{cartGuid:N}";
            var cartCustomer = new Customer { Id = 66, CustomerGuid = cartGuid };
            var oldItem = new ShoppingCartItem { Id = 9, ProductId = 100, Quantity = 1 };
            var newProduct = new Product
            {
                Id = 105,
                Sku = "ROSE-TEA-01",
                Name = "Rose Herbal Tea",
                Price = 8.00m,
                Published = true,
                ManageInventoryMethodId = (int)ManageInventoryMethod.DontManageStock
            };
            var newCartItem = new ShoppingCartItem { Id = 11, ProductId = 105, Quantity = 3, ShoppingCartType = ShoppingCartType.ShoppingCart };

            _customerServiceMock.Setup(x => x.GetCustomerByGuidAsync(cartGuid)).ReturnsAsync(cartCustomer);
            _genericAttributeServiceMock
                .Setup(x => x.GetAttributeAsync<string>(cartCustomer, "UcpCart.Status", 1, null!))
                .ReturnsAsync("active");
            _genericAttributeServiceMock
                .Setup(x => x.GetAttributeAsync<string>(cartCustomer, "UcpCart.ExpiresAtUtc", 1, null!))
                .ReturnsAsync(DateTime.UtcNow.AddHours(12).ToString("O", CultureInfo.InvariantCulture));
            _productServiceMock.Setup(x => x.GetProductBySkuAsync("ROSE-TEA-01")).ReturnsAsync(newProduct);
            _productServiceMock.Setup(x => x.GetProductByIdAsync(105)).ReturnsAsync(newProduct);
            _shoppingCartServiceMock
                .SetupSequence(x => x.GetShoppingCartAsync(cartCustomer, ShoppingCartType.ShoppingCart, 1, null, null, null))
                .ReturnsAsync(new List<ShoppingCartItem> { oldItem })
                .ReturnsAsync(new List<ShoppingCartItem> { newCartItem });
            _shoppingCartServiceMock
                .Setup(x => x.AddToCartAsync(cartCustomer, newProduct, ShoppingCartType.ShoppingCart, 1, null, 0m, null, null, 3, true, null))
                .ReturnsAsync(new List<string>());

            var request = new UcpCartRequest
            {
                LineItems = new List<UcpCartLineItemInput>
                {
                    new() { Item = new UcpCartItemInput { Id = "ROSE-TEA-01" }, Quantity = 3 }
                }
            };

            var result = await _controller.UpdateCart(cartId, request) as OkObjectResult;

            Assert.NotNull(result);
            var cart = Assert.IsType<UcpCartResponse>(result!.Value);
            Assert.Equal(cartId, cart.Id);
            Assert.Equal(2400L, cart.Totals.Single(t => t.Type == "total").Amount);
            _shoppingCartServiceMock.Verify(x => x.DeleteShoppingCartItemAsync(oldItem, false, false), Times.Once);
            _shoppingCartServiceMock.Verify(
                x => x.AddToCartAsync(cartCustomer, newProduct, ShoppingCartType.ShoppingCart, 1, null, 0m, null, null, 3, true, null),
                Times.Once);
        }

        [Fact]
        public async Task CancelCart_DeletesItemsAndMarksCanceled()
        {
            var cartGuid = Guid.NewGuid();
            var cartId = $"cart_{cartGuid:N}";
            var cartCustomer = new Customer { Id = 77, CustomerGuid = cartGuid };
            var existingItem = new ShoppingCartItem { Id = 10, ProductId = 101, Quantity = 1 };

            _customerServiceMock.Setup(x => x.GetCustomerByGuidAsync(cartGuid)).ReturnsAsync(cartCustomer);
            _genericAttributeServiceMock
                .Setup(x => x.GetAttributeAsync<string>(cartCustomer, "UcpCart.Status", 1, null!))
                .ReturnsAsync("active");
            _genericAttributeServiceMock
                .Setup(x => x.GetAttributeAsync<string>(cartCustomer, "UcpCart.ExpiresAtUtc", 1, null!))
                .ReturnsAsync(DateTime.UtcNow.AddHours(12).ToString("O", CultureInfo.InvariantCulture));
            _shoppingCartServiceMock
                .Setup(x => x.GetShoppingCartAsync(cartCustomer, ShoppingCartType.ShoppingCart, 1, null, null, null))
                .ReturnsAsync(new List<ShoppingCartItem> { existingItem });

            var result = await _controller.CancelCart(cartId) as OkObjectResult;

            Assert.NotNull(result);
            var response = Assert.IsType<UcpCartResponse>(result!.Value);
            Assert.Equal("canceled", response.Status);
            Assert.Empty(response.LineItems);
            _shoppingCartServiceMock.Verify(x => x.DeleteShoppingCartItemAsync(existingItem, false, false), Times.Once);
            _genericAttributeServiceMock.Verify(x => x.SaveAttributeAsync(cartCustomer, "UcpCart.Status", "canceled", 1), Times.Once);
        }

        [Fact]
        public async Task ContinueCart_HydratesVisitorCartAndRedirectsToCanonicalCart()
        {
            var cartGuid = Guid.NewGuid();
            var cartId = $"cart_{cartGuid:N}";
            var ucpCustomer = new Customer { Id = 88, CustomerGuid = cartGuid };
            var visitor = new Customer { Id = 99, CustomerGuid = Guid.NewGuid() };
            var product = new Product { Id = 101, Sku = "SKU-HANDOFF", Name = "Honey", Published = true };
            var ucpItem = new ShoppingCartItem { Id = 1, ProductId = 101, Quantity = 3, ShoppingCartType = ShoppingCartType.ShoppingCart };

            _customerServiceMock.Setup(x => x.GetCustomerByGuidAsync(cartGuid)).ReturnsAsync(ucpCustomer);
            _genericAttributeServiceMock
                .Setup(x => x.GetAttributeAsync<string>(ucpCustomer, "UcpCart.Status", 1, null!))
                .ReturnsAsync("active");
            _genericAttributeServiceMock
                .Setup(x => x.GetAttributeAsync<string>(ucpCustomer, "UcpCart.ExpiresAtUtc", 1, null!))
                .ReturnsAsync(DateTime.UtcNow.AddHours(12).ToString("O", CultureInfo.InvariantCulture));
            _shoppingCartServiceMock
                .Setup(x => x.GetShoppingCartAsync(ucpCustomer, ShoppingCartType.ShoppingCart, 1, null, null, null))
                .ReturnsAsync(new List<ShoppingCartItem> { ucpItem });
            _workContextMock.Setup(x => x.GetCurrentCustomerAsync()).ReturnsAsync(visitor);
            _shoppingCartServiceMock
                .Setup(x => x.GetShoppingCartAsync(visitor, ShoppingCartType.ShoppingCart, 1, null, null, null))
                .ReturnsAsync(new List<ShoppingCartItem>());
            _productServiceMock.Setup(x => x.GetProductByIdAsync(101)).ReturnsAsync(product);
            _shoppingCartServiceMock
                .Setup(x => x.FindShoppingCartItemInTheCartAsync(It.IsAny<IList<ShoppingCartItem>>(), ShoppingCartType.ShoppingCart, product, string.Empty, 0m, null, null))
                .ReturnsAsync((ShoppingCartItem)null!);

            var result = await _controller.ContinueCart(cartId) as RedirectResult;

            Assert.NotNull(result);
            Assert.Equal("https://www.rosecottagecroft.co.uk/cart", result!.Url);
            _shoppingCartServiceMock.Verify(
                x => x.AddToCartAsync(visitor, product, ShoppingCartType.ShoppingCart, 1, null, 0m, null, null, 3, true, null),
                Times.Once);
        }

        [Fact]
        public async Task HandleNotFound_Returns404WithUcpErrorObject()
        {
            var result = await _controller.HandleNotFound("openapi.json") as ObjectResult;

            Assert.NotNull(result);
            Assert.Equal(StatusCodes.Status404NotFound, result!.StatusCode);
            var error = Assert.IsType<UcpErrorResponse>(result.Value);
            Assert.Equal("error", error.Ucp.Status);
            Assert.Equal("not_found", error.Messages.Single().Code);
        }

        [Fact]
        public async Task CreateCart_Returns401UcpError_WhenRequireApiKeyEnabledAndHeaderMissingOrInvalid()
        {
            _ucpSettings.RequireApiKey = true;
            _ucpSettings.EncryptedApiKey = "ENC_SECRET";
            _encryptionServiceMock.Setup(x => x.DecryptText("ENC_SECRET", string.Empty)).Returns("ucp_live_valid_secret");

            var request = new UcpCartRequest
            {
                LineItems = new List<UcpCartLineItemInput> { new() { Item = new UcpCartItemInput { Id = "SKU-1" }, Quantity = 1 } }
            };

            // Missing header -> 401
            var missingResult = await _controller.CreateCart(request) as ObjectResult;
            Assert.NotNull(missingResult);
            Assert.Equal(StatusCodes.Status401Unauthorized, missingResult!.StatusCode);
            Assert.Equal("unauthorized", Assert.IsType<UcpErrorResponse>(missingResult.Value).Messages.Single().Code);
            Assert.Equal("ApiKey realm=\"ucp\"", _controller.Response.Headers["WWW-Authenticate"]);

            // Wrong key -> 401
            _controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
            _controller.HttpContext.Request.Headers["X-API-Key"] = "ucp_live_wrong_secret";
            var wrongResult = await _controller.CreateCart(request) as ObjectResult;
            Assert.NotNull(wrongResult);
            Assert.Equal(StatusCodes.Status401Unauthorized, wrongResult!.StatusCode);
            Assert.Equal("unauthorized", Assert.IsType<UcpErrorResponse>(wrongResult.Value).Messages.Single().Code);
        }

        [Fact]
        public async Task CreateCart_Succeeds_WhenRequireApiKeyEnabledAndValidHeaderProvided()
        {
            _ucpSettings.RequireApiKey = true;
            _ucpSettings.EncryptedApiKey = "ENC_SECRET";
            _encryptionServiceMock.Setup(x => x.DecryptText("ENC_SECRET", string.Empty)).Returns("ucp_live_valid_secret");
            _controller.HttpContext.Request.Headers["X-API-Key"] = "ucp_live_valid_secret";

            var cartGuid = Guid.NewGuid();
            var cartCustomer = new Customer { Id = 46, CustomerGuid = cartGuid };
            var product = new Product { Id = 101, Sku = "SKU-1", Name = "Soap", Price = 5.00m, Published = true, ManageInventoryMethodId = (int)ManageInventoryMethod.DontManageStock };

            _productServiceMock.Setup(x => x.GetProductBySkuAsync("SKU-1")).ReturnsAsync(product);
            _productServiceMock.Setup(x => x.GetProductByIdAsync(101)).ReturnsAsync(product);
            _customerServiceMock.Setup(x => x.InsertGuestCustomerAsync()).ReturnsAsync(cartCustomer);
            _shoppingCartServiceMock
                .Setup(x => x.AddToCartAsync(cartCustomer, product, ShoppingCartType.ShoppingCart, 1, null, 0m, null, null, 1, true, null))
                .ReturnsAsync(new List<string>());
            _shoppingCartServiceMock
                .Setup(x => x.GetShoppingCartAsync(cartCustomer, ShoppingCartType.ShoppingCart, 1, null, null, null))
                .ReturnsAsync(new List<ShoppingCartItem> { new() { Id = 1, ProductId = 101, Quantity = 1 } });

            var request = new UcpCartRequest
            {
                LineItems = new List<UcpCartLineItemInput> { new() { Item = new UcpCartItemInput { Id = "SKU-1" }, Quantity = 1 } }
            };

            var result = await _controller.CreateCart(request) as ObjectResult;

            Assert.NotNull(result);
            Assert.Equal(StatusCodes.Status201Created, result!.StatusCode);
        }

        [Fact]
        public async Task DiscoveryAndContinueCart_RemainPublic_WhenRequireApiKeyEnabled()
        {
            _ucpSettings.RequireApiKey = true;
            _ucpSettings.EncryptedApiKey = "ENC_SECRET";

            var rootResult = await _controller.GetManifest() as ContentResult;
            Assert.NotNull(rootResult);

            var leafResult = await _controller.GetVersionedManifest("2026-04-08") as ContentResult;
            Assert.NotNull(leafResult);

            var continueResult = await _controller.ContinueCart("cart_invalid") as RedirectResult;
            Assert.NotNull(continueResult);
            Assert.Equal("https://www.rosecottagecroft.co.uk/cart", continueResult!.Url);
        }

        [Fact]
        public async Task AdminGenerateApiKey_EncryptsAndStoresGeneratedToken()
        {
            var settingServiceMock = new Mock<ISettingService>();
            var notificationServiceMock = new Mock<INotificationService>();
            var encryptionServiceMock = new Mock<IEncryptionService>();
            string? capturedPlain = null;
            encryptionServiceMock
                .Setup(x => x.EncryptText(It.IsAny<string>(), string.Empty))
                .Callback<string, string>((plain, _) => capturedPlain = plain)
                .Returns<string, string>((plain, _) => $"ENC::{plain}");

            var settings = new UcpSettings();
            var adminController = new UcpAdminController(
                settingServiceMock.Object,
                notificationServiceMock.Object,
                encryptionServiceMock.Object,
                settings);

            var result = await adminController.GenerateApiKey() as RedirectToActionResult;

            Assert.NotNull(result);
            Assert.Equal(nameof(UcpAdminController.Configure), result!.ActionName);
            Assert.NotNull(capturedPlain);
            Assert.StartsWith("ucp_live_", capturedPlain);
            Assert.Equal($"ENC::{capturedPlain}", settings.EncryptedApiKey);
            settingServiceMock.Verify(x => x.SaveSettingAsync(settings, 0), Times.Once);
        }

        [Fact]
        public void RateLimiterPolicy_ResolvesCfConnectingIpAndSplitsReadWriteBuckets()
        {
            var policy = new UcpAgentRateLimiterPolicy();
            var services = new ServiceCollection()
                .AddSingleton(new UcpSettings { PermitLimit = 50, WindowInSeconds = 60, QueueLimit = 0 })
                .BuildServiceProvider();

            var getContext = new DefaultHttpContext { RequestServices = services };
            getContext.Request.Method = HttpMethods.Get;
            getContext.Connection.RemoteIpAddress = IPAddress.Parse("172.70.1.1");
            getContext.Request.Headers["CF-Connecting-IP"] = "203.0.113.42";

            var postContext = new DefaultHttpContext { RequestServices = services };
            postContext.Request.Method = HttpMethods.Post;
            postContext.Connection.RemoteIpAddress = IPAddress.Parse("172.70.1.1");
            postContext.Request.Headers["CF-Connecting-IP"] = "203.0.113.42";

            Assert.Equal("203.0.113.42", UcpAgentRateLimiterPolicy.ResolveClientIp(getContext));
            Assert.Equal("read:203.0.113.42", policy.GetPartition(getContext).PartitionKey);
            Assert.Equal("write:203.0.113.42", policy.GetPartition(postContext).PartitionKey);

            // Invalid CF-Connecting-IP falls back to RemoteIpAddress
            var spoofContext = new DefaultHttpContext { RequestServices = services };
            spoofContext.Connection.RemoteIpAddress = IPAddress.Parse("198.51.100.7");
            spoofContext.Request.Headers["CF-Connecting-IP"] = "not-an-ip";
            Assert.Equal("198.51.100.7", UcpAgentRateLimiterPolicy.ResolveClientIp(spoofContext));

            // Shopper browser handoff should bypass agent rate limiting
            var continueMethod = typeof(UcpApiController).GetMethod(nameof(UcpApiController.ContinueCart));
            Assert.NotNull(continueMethod);
            Assert.Single(continueMethod!.GetCustomAttributes(typeof(DisableRateLimitingAttribute), true));
        }

        [Fact]
        public void UcpApiController_HasRateLimitingAndIgnoreAntiforgeryAttributes()
        {
            var type = typeof(UcpApiController);
            var rateLimit = type.GetCustomAttributes(typeof(EnableRateLimitingAttribute), true)
                .Cast<EnableRateLimitingAttribute>()
                .SingleOrDefault();
            var ignoreAntiforgery = type.GetCustomAttributes(typeof(IgnoreAntiforgeryTokenAttribute), true)
                .SingleOrDefault();

            Assert.NotNull(rateLimit);
            Assert.Equal("UcpAgentPolicy", rateLimit!.PolicyName);
            Assert.NotNull(ignoreAntiforgery);
        }

        [Fact]
        public void NewtonsoftJson_SerializesAndDeserializesSnakeCaseUcpContracts()
        {
            // Mirrors Nop.Web.Framework's AddNewtonsoftJson(DefaultContractResolver) setup
            var settings = new JsonSerializerSettings { ContractResolver = new DefaultContractResolver() };

            const string incomingJson = """{"line_items":[{"item":{"id":"SKU-UK-1"},"quantity":2}],"context":{"address_country":"GB"}}""";
            var parsed = JsonConvert.DeserializeObject<UcpCartRequest>(incomingJson, settings);

            Assert.NotNull(parsed);
            Assert.Single(parsed!.LineItems!);
            Assert.Equal("SKU-UK-1", parsed.LineItems![0].Item!.Id);
            Assert.Equal(2, parsed.LineItems[0].Quantity);
            Assert.Equal("GB", parsed.Context!.AddressCountry);

            var response = new UcpCartResponse
            {
                Ucp = new UcpEnvelope { Version = "2026-08-25" },
                Id = "cart_123",
                Currency = "GBP",
                ContinueUrl = "https://www.rosecottagecroft.co.uk/ucp/cart/cart_123",
                LineItems = new List<UcpCartLineItem>
                {
                    new()
                    {
                        Id = "li_1",
                        Item = new UcpCartItem { Id = "SKU-UK-1", Title = "Item", Price = 1250 },
                        Quantity = 2,
                        Totals = new List<UcpTotal> { new() { Type = "total", Amount = 2500 } }
                    }
                },
                Totals = new List<UcpTotal> { new() { Type = "total", Amount = 2500 } }
            };

            var serialized = JsonConvert.SerializeObject(response, settings);
            Assert.Contains("\"line_items\"", serialized);
            Assert.Contains("\"continue_url\"", serialized);
            Assert.DoesNotContain("\"LineItems\"", serialized);
            Assert.DoesNotContain("\"messages\"", serialized);
        }
    }
}
