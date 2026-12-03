using Moq;
using StackExchange.Redis;
using TATA.BACKEND.PROYECTO1.CORE.Core.Settings;
using TATA.BACKEND.PROYECTO1.CORE.Infrastructure.Shared;

namespace TATA.BACKEND.PROYECTO1.Tests.Unit;

/// <summary>
/// Pruebas de RedisSessionService con un IDatabase simulado: claves, TTL y canje del ticket.
/// </summary>
public class RedisSessionServiceTests
{
    private readonly Mock<IDatabase> _db = new();
    private readonly RedisSessionService _service;

    public RedisSessionServiceTests()
    {
        var redis = new Mock<IConnectionMultiplexer>();
        redis.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object?>())).Returns(_db.Object);
        _service = new RedisSessionService(redis.Object);
    }

    private List<(string Clave, string Valor)> Escrituras() =>
        _db.Invocations
            .Where(i => i.Method.Name == nameof(IDatabase.StringSetAsync))
            .Select(i => (((RedisKey)i.Arguments[0]).ToString(), ((RedisValue)i.Arguments[1]).ToString()))
            .ToList();

    [Fact]
    public async Task CrearSesion_guarda_la_sesion_y_un_ticket_de_un_solo_uso()
    {
        var sesion = await _service.CrearSesionAsync(7, "jti-123");

        Assert.Equal(1800, sesion.ExpiresAt - sesion.StartedAt);
        Assert.False(string.IsNullOrEmpty(sesion.Ticket));

        var escrituras = Escrituras();
        Assert.Equal(2, escrituras.Count);
        Assert.Contains(escrituras, e => e.Clave == "SLI_SESSION_jti-123" && e.Valor.Contains("\"user_id\":7"));
        Assert.Contains(escrituras, e => e.Clave == $"SLI_TICKET_{sesion.Ticket}" && e.Valor == "jti-123");
    }

    [Fact]
    public async Task EliminarSesion_borra_la_clave_de_la_sesion()
    {
        await _service.EliminarSesionAsync("jti-123");

        _db.Verify(d => d.KeyDeleteAsync((RedisKey)"SLI_SESSION_jti-123", It.IsAny<CommandFlags>()), Times.Once);
    }

    [Fact]
    public async Task CanjearTicket_devuelve_el_jti_si_el_ticket_existe()
    {
        _db.Setup(d => d.StringGetDeleteAsync((RedisKey)"SLI_TICKET_abc", It.IsAny<CommandFlags>()))
           .ReturnsAsync((RedisValue)"jti-123");

        Assert.Equal("jti-123", await _service.CanjearTicketAsync("abc"));
    }

    [Fact]
    public async Task CanjearTicket_devuelve_null_si_el_ticket_no_existe_o_ya_se_uso()
    {
        _db.Setup(d => d.StringGetDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
           .ReturnsAsync(RedisValue.Null);

        Assert.Null(await _service.CanjearTicketAsync("usado"));
    }

    [Fact]
    public void RedisSettings_por_defecto_no_usa_TLS()
    {
        var settings = new RedisSettings();

        Assert.Equal(string.Empty, settings.ConnectionString);
        Assert.False(settings.Ssl);
    }
}
