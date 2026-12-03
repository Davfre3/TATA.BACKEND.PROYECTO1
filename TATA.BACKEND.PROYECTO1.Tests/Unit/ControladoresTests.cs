using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using TATA.BACKEND.PROYECTO1.API.Controllers;
using TATA.BACKEND.PROYECTO1.CORE.Core.DTOs;
using TATA.BACKEND.PROYECTO1.CORE.Core.Interfaces;
using TATA.BACKEND.PROYECTO1.CORE.Core.Services;

namespace TATA.BACKEND.PROYECTO1.Tests.Unit;

/// <summary>
/// Pruebas unitarias de los endpoints de sesión (logout y confirmar-sesion) y de la
/// validación de Solicitud, con los servicios simulados.
/// </summary>
public class ControladoresTests
{
    private readonly Mock<IUsuarioService> _usuarioService = new();
    private readonly Mock<ILogService> _logService = new();
    private readonly Mock<ISessionService> _sessionService = new();
    private readonly Mock<ISolicitudService> _solicitudService = new();

    private static ControllerContext ContextoCon(params Claim[] claims) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"))
        }
    };

    private UsuarioController CrearUsuarioController(params Claim[] claims) =>
        new(_usuarioService.Object, _logService.Object, _sessionService.Object)
        {
            ControllerContext = ContextoCon(claims)
        };

    private SolicitudController CrearSolicitudController() =>
        new(_solicitudService.Object, _logService.Object)
        {
            ControllerContext = ContextoCon(new Claim(ClaimTypes.NameIdentifier, "5"))
        };

    // ---------- Logout ----------

    [Fact]
    public async Task Logout_con_jti_elimina_la_sesion()
    {
        var controller = CrearUsuarioController(new Claim(JwtRegisteredClaimNames.Jti, "jti-1"));

        var resultado = await controller.Logout();

        Assert.IsType<OkObjectResult>(resultado);
        _sessionService.Verify(s => s.EliminarSesionAsync("jti-1"), Times.Once);
    }

    [Fact]
    public async Task Logout_sin_jti_responde_ok_sin_tocar_redis()
    {
        var controller = CrearUsuarioController();

        var resultado = await controller.Logout();

        Assert.IsType<OkObjectResult>(resultado);
        _sessionService.Verify(s => s.EliminarSesionAsync(It.IsAny<string>()), Times.Never);
    }

    // ---------- Confirmar sesión ----------

    [Fact]
    public async Task ConfirmarSesion_con_ticket_valido_responde_ok()
    {
        _sessionService.Setup(s => s.CanjearTicketAsync("t1")).ReturnsAsync("jti-1");
        var controller = CrearUsuarioController(new Claim(JwtRegisteredClaimNames.Jti, "jti-1"));

        var resultado = await controller.ConfirmarSesion(new ConfirmarSesionDTO { Ticket = "t1" });

        Assert.IsType<OkObjectResult>(resultado);
    }

    [Fact]
    public async Task ConfirmarSesion_con_ticket_de_otra_sesion_responde_401()
    {
        _sessionService.Setup(s => s.CanjearTicketAsync("t1")).ReturnsAsync("otro-jti");
        var controller = CrearUsuarioController(new Claim(JwtRegisteredClaimNames.Jti, "jti-1"));

        var resultado = await controller.ConfirmarSesion(new ConfirmarSesionDTO { Ticket = "t1" });

        Assert.IsType<UnauthorizedObjectResult>(resultado);
    }

    [Fact]
    public async Task ConfirmarSesion_sin_ticket_responde_401_sin_consultar_redis()
    {
        var controller = CrearUsuarioController(new Claim(JwtRegisteredClaimNames.Jti, "jti-1"));

        var resultado = await controller.ConfirmarSesion(new ConfirmarSesionDTO { Ticket = " " });

        Assert.IsType<UnauthorizedObjectResult>(resultado);
        _sessionService.Verify(s => s.CanjearTicketAsync(It.IsAny<string>()), Times.Never);
    }

    // ---------- Solicitud: errores de validación del servicio ----------

    [Fact]
    public async Task CrearSolicitud_con_datos_invalidos_responde_400()
    {
        _solicitudService.Setup(s => s.CreateAsync(It.IsAny<SolicitudCreateDto>()))
            .ThrowsAsync(new ArgumentException("IdSla no existe"));

        var resultado = await CrearSolicitudController().Create(new SolicitudCreateDto());

        var badRequest = Assert.IsType<BadRequestObjectResult>(resultado);
        Assert.Contains("IdSla no existe", badRequest.Value!.ToString());
    }

    [Fact]
    public async Task ActualizarSolicitud_con_datos_invalidos_responde_400()
    {
        _solicitudService.Setup(s => s.UpdateAsync(3, It.IsAny<SolicitudUpdateDto>()))
            .ThrowsAsync(new ArgumentException("IdPersonal no existe"));

        var resultado = await CrearSolicitudController().Update(3, new SolicitudUpdateDto());

        var badRequest = Assert.IsType<BadRequestObjectResult>(resultado);
        Assert.Contains("IdPersonal no existe", badRequest.Value!.ToString());
    }

    // ---------- Email: cuerpo vacío ----------

    private EmailController CrearEmailController() =>
        new(Mock.Of<IEmailAutomationService>(), Mock.Of<IEmailConfigService>(),
            Mock.Of<ILogger<EmailController>>(), _logService.Object)
        {
            ControllerContext = ContextoCon(new Claim(ClaimTypes.NameIdentifier, "5"))
        };

    [Fact]
    public async Task Broadcast_sin_cuerpo_responde_400()
    {
        var resultado = await CrearEmailController().SendBroadcast(null!);

        Assert.IsType<BadRequestObjectResult>(resultado);
    }

    [Fact]
    public async Task Notificacion_sin_cuerpo_responde_400()
    {
        var resultado = await CrearEmailController().SendNotification(null!);

        Assert.IsType<BadRequestObjectResult>(resultado);
    }
}
