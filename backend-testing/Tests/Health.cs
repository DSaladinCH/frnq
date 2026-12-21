using Allure.Xunit.Attributes;
using System.Net;
using Xunit;

namespace DSaladin.Frnq.Api.Testing.Tests;

[AllureSuite("Health")]
public class Health : TestBase
{
	[Fact]
	public async Task HealthEndpoint_ReturnsHealthy_WithoutAuthentication()
	{
		HttpResponseMessage response = await HttpClient.GetAsync("health");

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
	}
}
