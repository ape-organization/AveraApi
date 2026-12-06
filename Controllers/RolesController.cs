using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Data;
using PharmacyAPI.Models;
using PharmacyAPI.Models.Authentication;

namespace PharmacyAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class RolesController : ControllerBase
    {
        private readonly PharmacyDbContext _context;
        private readonly RoleManager<ApplicationRole> roleManager;
        public RolesController(PharmacyDbContext context,
            RoleManager<ApplicationRole> _roleManager)
        {
            _context = context;
            roleManager = _roleManager;
        }

        [HttpGet]
        public async Task<ActionResult<IEnumerable<Role>>> GetRoles()
        {
            var roles = await roleManager.Roles
        .Select(r => r.Name)
        .ToListAsync();

            return Ok(roles);
        }

       

      

        // Role ids are strings (e.g. "role-admin"); the old int parameter
        // made every call fail with a 500.
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteRole(string id)
        {
            var role = await roleManager.FindByIdAsync(id);
            if (role == null) return NotFound();

            // Deleting a role that users still have would silently
            // strip their permissions.
            var inUse = await _context.UserRoles.AnyAsync(ur => ur.RoleId == role.Id);
            if (inUse)
            {
                return Conflict(new
                {
                    message = "لا يمكن حذف دور مرتبط بمستخدمين"
                });
            }

            await roleManager.DeleteAsync(role);
            return NoContent();
        }
    }
}
