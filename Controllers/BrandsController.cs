using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PharmacyAPI.Models;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class BrandsController : ControllerBase
    {
        private readonly IBrandService _brandService;


        public BrandsController(
            IBrandService brandService)
        {
            _brandService = brandService;
        }


        // =====================================================
        // GET ALL
        // =====================================================

        [HttpGet]
        [AllowAnonymous]
        public async Task<ActionResult<List<Brand>>>
            GetBrands(
                CancellationToken cancellationToken)
        {
            var brands = await _brandService
                .GetBrands(cancellationToken);

            return Ok(brands);
        }


        // =====================================================
        // GET BY ID
        // =====================================================

        [HttpGet("{id:int}")]
        public async Task<ActionResult<Brand>>
            GetBrand(
                int id,
                CancellationToken cancellationToken)
        {
            var brand = await _brandService
                .GetBrand(
                    id,
                    cancellationToken);


            if (brand is null)
            {
                return NotFound();
            }


            return Ok(brand);
        }


        // =====================================================
        // CREATE
        // =====================================================

        [HttpPost]
        [Consumes("multipart/form-data")]
        public async Task<ActionResult<Brand>>
            CreateBrand(
                [FromForm] BrandRequest request,
                CancellationToken cancellationToken)
        {
           
            if (request is null)
            {
                return BadRequest(
                    "بيانات العلامه التجارية مطلوبه");
            }


            if (string.IsNullOrWhiteSpace(request.NameEn) &&
                string.IsNullOrWhiteSpace(request.NameAr))
            {
                return BadRequest(
                    "الاسم مطلوب");
            }


            try
            {
                var brand = await _brandService
                    .CreateBrand(
                        request,
                        cancellationToken);


                return CreatedAtAction(
                    nameof(GetBrand),
                    new
                    {
                        id = brand.Id
                    },
                    brand);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(ex.Message);
            }
        }


        // =====================================================
        // UPDATE
        // =====================================================

        [HttpPut("{id:int}")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult>
            UpdateBrand(
                int id,
                [FromForm] BrandRequest request,
                CancellationToken cancellationToken)
        {
            if (request is null)
            {
                return BadRequest(
                    "بيانات العلامه التجاريه مطلوبه");
            }


            if (string.IsNullOrWhiteSpace(request.NameEn) &&
                string.IsNullOrWhiteSpace(request.NameAr))
            {
                return BadRequest(
                    "الاسم مطلوب");
            }


            try
            {
                var result = await _brandService
                    .UpdateBrand(
                        id,
                        request,
                        cancellationToken);


                if (!result)
                {
                    return NotFound();
                }


                return Ok(true);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(ex.Message);
            }
        }


        // =====================================================
        // CHECK BRAND DISCOUNT (nothing is changed)
        // GET: api/brands/5/discount/check?percentage=20
        // =====================================================

        [HttpGet("{id:int}/discount/check")]
        public async Task<IActionResult> CheckDiscount(
            int id,
            decimal percentage,
            CancellationToken cancellationToken)
        {
            try
            {
                var result = await _brandService.CheckBrandDiscount(
                    id,
                    percentage,
                    cancellationToken);

                if (result is null)
                {
                    return NotFound(new
                    {
                        message = "العلامه التجاريه غير موجوده"
                    });
                }

                return Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new
                {
                    message = ex.Message
                });
            }
        }


        // =====================================================
        // APPLY BRAND DISCOUNT
        // PUT: api/brands/5/discount   body: { "percentage": 20 }
        //
        // 400 with lossProducts if any product would be sold
        // below its cost; nothing is changed in that case.
        // =====================================================

        [HttpPut("{id:int}/discount")]
        public async Task<IActionResult> ApplyDiscount(
            int id,
            [FromBody] BrandDiscountRequest request,
            CancellationToken cancellationToken)
        {
            try
            {
                var result = await _brandService.ApplyBrandDiscount(
                    id,
                    request.Percentage,
                    cancellationToken);

                if (result is null)
                {
                    return NotFound(new
                    {
                        message = "العلامه التجاريه غير موجوده"
                    });
                }

                return result.Applied
                    ? Ok(result)
                    : BadRequest(result);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new
                {
                    message = ex.Message
                });
            }
        }


        // =====================================================
        // REMOVE BRAND DISCOUNT
        // DELETE: api/brands/5/discount
        // =====================================================

        [HttpDelete("{id:int}/discount")]
        public async Task<IActionResult> RemoveDiscount(
            int id,
            CancellationToken cancellationToken)
        {
            var result = await _brandService.RemoveBrandDiscount(
                id,
                cancellationToken);

            if (result is null)
            {
                return NotFound(new
                {
                    message = "العلامه التجاريه غير موجوده"
                });
            }

            return Ok(result);
        }


        // =====================================================
        // DELETE
        // =====================================================

        [HttpDelete("{id:int}")]
        public async Task<IActionResult>
            DeleteBrand(
                int id,
                CancellationToken cancellationToken)
        {
            var result = await _brandService
                .DeleteBrand(
                    id,
                    cancellationToken);


            if (!result)
            {
                return NotFound();
            }


            return NoContent();
        }
    }
}