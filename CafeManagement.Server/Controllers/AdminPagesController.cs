using Microsoft.AspNetCore.Mvc;

namespace CafeManagement.Server.Controllers;

public class AdminPagesController : Controller
{
    [Route("/admin")]
    public IActionResult Index()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "wwwroot", "admin", "index.html");
        if (!System.IO.File.Exists(path))
        {
            path = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "admin", "index.html");
        }
        return PhysicalFile(path, "text/html");
    }

    [Route("/")]
    public IActionResult Home()
    {
        return RedirectToAction("Index");
    }
}