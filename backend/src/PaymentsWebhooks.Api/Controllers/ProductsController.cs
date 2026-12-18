using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PaymentsWebhooks.Api.Data;
using PaymentsWebhooks.Api.Models.Dtos;

namespace PaymentsWebhooks.Api.Controllers;

[ApiController]
[Route("api/products")]
public class ProductsController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<ProductResponse>>> GetAll(CancellationToken cancellationToken)
    {
        var products = await db.Products
            .OrderBy(p => p.Name)
            .Select(p => new ProductResponse(p.Id, p.Name, p.Description, p.PriceInPaise, p.Currency))
            .ToListAsync(cancellationToken);

        return Ok(products);
    }
}
