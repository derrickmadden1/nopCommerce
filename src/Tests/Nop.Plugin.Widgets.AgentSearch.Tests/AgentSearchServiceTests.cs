using System.Collections.Generic;
using System.Threading.Tasks;
using Moq;
using Nop.Core;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Directory;
using Nop.Core.Domain.Media;
using Nop.Core.Domain.Stores;
using Nop.Plugin.Widgets.AgentSearch.Models;
using Nop.Plugin.Widgets.AgentSearch.Services;
using Nop.Services.Catalog;
using Nop.Services.Directory;
using Nop.Services.Helpers;
using Nop.Services.Media;
using Nop.Services.Seo;
using Nop.Web.Framework.Mvc.Routing;
using Xunit;

namespace Nop.Plugin.Widgets.AgentSearch.Tests
{
    public class AgentSearchServiceTests
    {
        private readonly Mock<IAzureProductSearchClient> _searchClientMock = new();
        private readonly Mock<IQueryUnderstandingService> _queryUnderstandingMock = new();
        private readonly Mock<IProductService> _productServiceMock = new();
        private readonly Mock<IManufacturerService> _manufacturerServiceMock = new();
        private readonly Mock<ICountryService> _countryServiceMock = new();
        private readonly Mock<IStoreContext> _storeContextMock = new();
        private readonly Mock<IPictureService> _pictureServiceMock = new();
        private readonly Mock<IUrlRecordService> _urlRecordServiceMock = new();
        private readonly Mock<IWebHelper> _webHelperMock = new();
        private readonly Mock<INopUrlHelper> _nopUrlHelperMock = new();
        private readonly MediaSettings _mediaSettings = new() { ProductDetailsPictureSize = 550 };
        private readonly AgentSearchSettings _settings = new() { Enabled = true, MaxResultsDefault = 10, MaxResultsCap = 25 };

        private readonly AgentSearchService _service;

        public AgentSearchServiceTests()
        {
            _storeContextMock
                .Setup(s => s.GetCurrentStoreAsync())
                .ReturnsAsync(new Store { Id = 1, Name = "Rose Cottage Croft" });

            _webHelperMock
                .Setup(w => w.GetStoreLocation(It.IsAny<bool?>()))
                .Returns("https://rosecottagecroft.co.uk/");

            _urlRecordServiceMock
                .Setup(u => u.GetSeNameAsync(It.IsAny<Product>(), It.IsAny<int?>(), It.IsAny<bool>(), It.IsAny<bool>()))
                .ReturnsAsync("sample-product");

            _pictureServiceMock
                .Setup(p => p.GetPicturesByProductIdAsync(It.IsAny<int>(), It.IsAny<int>()))
                .ReturnsAsync(new List<Picture>());

            _pictureServiceMock
                .Setup(p => p.GetDefaultPictureUrlAsync(It.IsAny<int>(), It.IsAny<PictureType>(), It.IsAny<string>()))
                .ReturnsAsync("https://rosecottagecroft.co.uk/images/default.webp");

            _countryServiceMock
                .Setup(c => c.GetAllCountriesForShippingAsync(It.IsAny<int>(), It.IsAny<bool>()))
                .ReturnsAsync(new List<Country>
                {
                    new Country { Id = 1, Name = "United Kingdom", TwoLetterIsoCode = "GB", AllowsShipping = true, Published = true }
                });

            _manufacturerServiceMock
                .Setup(m => m.GetProductManufacturerIdsAsync(It.IsAny<int[]>()))
                .ReturnsAsync(new Dictionary<int, int[]>());

            _service = new AgentSearchService(
                _searchClientMock.Object,
                _queryUnderstandingMock.Object,
                _productServiceMock.Object,
                _manufacturerServiceMock.Object,
                _countryServiceMock.Object,
                _storeContextMock.Object,
                _pictureServiceMock.Object,
                _urlRecordServiceMock.Object,
                _webHelperMock.Object,
                _nopUrlHelperMock.Object,
                _mediaSettings);
        }

        [Fact]
        public async Task SearchAsync_EnrichesManufacturerNamesFromCatalog_IgnoringDeletedManufacturers()
        {
            _searchClientMock
                .Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<AgentSearchFilters>(), It.IsAny<int>()))
                .ReturnsAsync(new AzureSearchQueryResult
                {
                    Total = 1,
                    Products = new List<AgentProductResult>
                    {
                        new AgentProductResult { Id = "101", Name = "Highland Jumper" }
                    }
                });

            _productServiceMock
                .Setup(p => p.GetProductsByIdsAsync(It.IsAny<int[]>()))
                .ReturnsAsync(new List<Product>
                {
                    new Product { Id = 101, Name = "Highland Jumper", Published = true, VisibleIndividually = true, IsShipEnabled = true }
                });

            _manufacturerServiceMock
                .Setup(m => m.GetProductManufacturerIdsAsync(It.IsAny<int[]>()))
                .ReturnsAsync(new Dictionary<int, int[]>
                {
                    [101] = new[] { 10, 11 }
                });

            _manufacturerServiceMock
                .Setup(m => m.GetManufacturersByIdsAsync(It.IsAny<int[]>()))
                .ReturnsAsync(new List<Manufacturer>
                {
                    new Manufacturer { Id = 10, Name = "Scottish Wool Co", Deleted = false, Published = true },
                    new Manufacturer { Id = 11, Name = "Deleted Brand", Deleted = true, Published = true }
                });

            var response = await _service.SearchAsync(new AgentSearchRequest { Query = "jumper" }, _settings);

            var product = Assert.Single(response.Results);
            Assert.Equal(new[] { "Scottish Wool Co" }, product.ManufacturerNames);
            Assert.Equal(new[] { "GB" }, product.ShipsTo);
        }

        [Fact]
        public async Task SearchAsync_WhenNoManufacturerMapped_FallsBackToStoreName()
        {
            _searchClientMock
                .Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<AgentSearchFilters>(), It.IsAny<int>()))
                .ReturnsAsync(new AzureSearchQueryResult
                {
                    Total = 1,
                    Products = new List<AgentProductResult>
                    {
                        new AgentProductResult { Id = "102", Name = "Croft Soap" }
                    }
                });

            _productServiceMock
                .Setup(p => p.GetProductsByIdsAsync(It.IsAny<int[]>()))
                .ReturnsAsync(new List<Product>
                {
                    new Product { Id = 102, Name = "Croft Soap", Published = true, VisibleIndividually = true, IsShipEnabled = true }
                });

            var response = await _service.SearchAsync(new AgentSearchRequest { Query = "soap" }, _settings);

            var product = Assert.Single(response.Results);
            Assert.Equal(new[] { "Rose Cottage Croft" }, product.ManufacturerNames);
        }

        [Fact]
        public async Task SearchAsync_WhenNoShippingCountriesConfigured_DefaultsShipsToGB()
        {
            _countryServiceMock
                .Setup(c => c.GetAllCountriesForShippingAsync(It.IsAny<int>(), It.IsAny<bool>()))
                .ReturnsAsync(new List<Country>());

            _searchClientMock
                .Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<AgentSearchFilters>(), It.IsAny<int>()))
                .ReturnsAsync(new AzureSearchQueryResult
                {
                    Total = 1,
                    Products = new List<AgentProductResult>
                    {
                        new AgentProductResult { Id = "103", Name = "Wool Throw" }
                    }
                });

            _productServiceMock
                .Setup(p => p.GetProductsByIdsAsync(It.IsAny<int[]>()))
                .ReturnsAsync(new List<Product>
                {
                    new Product { Id = 103, Name = "Wool Throw", Published = true, VisibleIndividually = true, IsShipEnabled = true }
                });

            var response = await _service.SearchAsync(new AgentSearchRequest { Query = "throw" }, _settings);

            var product = Assert.Single(response.Results);
            Assert.Equal(new[] { "GB" }, product.ShipsTo);
        }

        [Fact]
        public async Task SearchAsync_NonShippableDigitalProduct_HasEmptyShipsTo()
        {
            _searchClientMock
                .Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<AgentSearchFilters>(), It.IsAny<int>()))
                .ReturnsAsync(new AzureSearchQueryResult
                {
                    Total = 1,
                    Products = new List<AgentProductResult>
                    {
                        new AgentProductResult { Id = "104", Name = "Digital Gift Card" }
                    }
                });

            _productServiceMock
                .Setup(p => p.GetProductsByIdsAsync(It.IsAny<int[]>()))
                .ReturnsAsync(new List<Product>
                {
                    new Product { Id = 104, Name = "Digital Gift Card", Published = true, VisibleIndividually = true, IsShipEnabled = false, IsGiftCard = true }
                });

            var response = await _service.SearchAsync(new AgentSearchRequest { Query = "gift card" }, _settings);

            var product = Assert.Single(response.Results);
            Assert.Empty(product.ShipsTo);
        }

        [Theory]
        [InlineData("GB", 1)]
        [InlineData("UK", 1)]
        [InlineData("US", 0)]
        public async Task SearchAsync_ShipsToFilter_MatchesGBAndUKAliasAndExcludesNonMatchingCountries(string shipsTo, int expectedCount)
        {
            _searchClientMock
                .Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<AgentSearchFilters>(), It.IsAny<int>()))
                .ReturnsAsync(new AzureSearchQueryResult
                {
                    Total = 1,
                    Products = new List<AgentProductResult>
                    {
                        new AgentProductResult { Id = "105", Name = "Tweed Scarf" }
                    }
                });

            _productServiceMock
                .Setup(p => p.GetProductsByIdsAsync(It.IsAny<int[]>()))
                .ReturnsAsync(new List<Product>
                {
                    new Product { Id = 105, Name = "Tweed Scarf", Published = true, VisibleIndividually = true, IsShipEnabled = true }
                });

            var response = await _service.SearchAsync(new AgentSearchRequest
            {
                Query = "scarf",
                Filters = new AgentSearchFilters { ShipsTo = shipsTo }
            }, _settings);

            Assert.Equal(expectedCount, response.Total);
            Assert.Equal(expectedCount, response.Results.Count);
        }
    }
}
