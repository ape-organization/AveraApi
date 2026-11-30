using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Models.Responses;

namespace PharmacyAPI.Filters
{
    /// <summary>
    /// Removes the cost price (ActualPrice) from product responses for callers
    /// without a valid token, so store visitors can't see the profit margin.
    /// Admin requests (with a JWT) still receive it.
    ///
    /// Copies are returned instead of editing the objects in place, because
    /// the originals may be shared through the catalog cache.
    /// </summary>
    public sealed class HideCostPriceFilter : IAsyncResultFilter
    {
        public Task OnResultExecutionAsync(
            ResultExecutingContext context,
            ResultExecutionDelegate next)
        {
            if (context.HttpContext.User.Identity?.IsAuthenticated != true &&
                context.Result is ObjectResult { Value: not null } result)
            {
                result.Value = StripCost(result.Value);
            }

            return next();
        }

        private static object StripCost(object value) => value switch
        {
            ProductResponseDto product => product.WithoutCost(),
            SubProductResponseDto product => product.WithoutCost(),

            IEnumerable<ProductResponseDto> products =>
                products.Select(p => p.WithoutCost()).ToList(),

            IEnumerable<SubProductResponseDto> products =>
                products.Select(p => p.WithoutCost()).ToList(),

            PagedResponse<ProductResponseDto> page => new PagedResponse<ProductResponseDto>
            {
                Items = page.Items.Select(p => p.WithoutCost()).ToList(),
                Page = page.Page,
                PageSize = page.PageSize,
                TotalCount = page.TotalCount,
                TotalPages = page.TotalPages,
                HasMore = page.HasMore
            },

            _ => value
        };
    }
}
