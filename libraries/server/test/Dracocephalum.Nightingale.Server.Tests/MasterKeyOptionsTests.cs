using Microsoft.Extensions.Configuration;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests;

public sealed class MasterKeyOptionsTests
{
    private static readonly string Key = Convert.ToBase64String(new byte[NightingaleOptionsBase.MasterKeyOptions.MinimumKeyLength]);

    [Fact]
    public void Validate_WhenNoKeyIsConfigured_ShouldAccept()
    {
        // Arrange
        var sut = new NightingaleOptionsBase.MasterKeyOptions();

        // Act & Assert
        Should.NotThrow(sut.Validate);
    }

    [Fact]
    public void Validate_WhenTheActiveKeyIsAmongTheKeys_ShouldAccept()
    {
        // Arrange
        var sut = new NightingaleOptionsBase.MasterKeyOptions { ActiveId = 2, Keys = { [1] = Key, [2] = Key } };

        // Act & Assert
        Should.NotThrow(sut.Validate);
    }

    [Fact]
    public void Validate_WhenTheActiveIdIsNotAmongTheKeys_ShouldRefuse()
    {
        // Arrange
        var sut = new NightingaleOptionsBase.MasterKeyOptions { ActiveId = 3, Keys = { [1] = Key } };

        // Act & Assert
        Should.Throw<InvalidOperationException>(sut.Validate).Message.ShouldContain("ActiveId is 3");
    }

    [Fact]
    public void Validate_WhenAnIdIsNotPositive_ShouldRefuse()
    {
        // Arrange
        var sut = new NightingaleOptionsBase.MasterKeyOptions { ActiveId = 0, Keys = { [0] = Key } };

        // Act & Assert
        Should.Throw<InvalidOperationException>(sut.Validate).Message.ShouldContain("an id is 1 or more");
    }

    [Theory]
    [InlineData("", "is not base64")]
    [InlineData("not base64 at all!", "is not base64")]
    [InlineData("c2hvcnQ=", "is 5 bytes")]
    public void Validate_WhenAKeyIsNotOne_ShouldRefuseNamingItsIdAndNotShowingIt(string key, string expected)
    {
        // Arrange
        var sut = new NightingaleOptionsBase.MasterKeyOptions { ActiveId = 1, Keys = { [1] = key } };

        // Act
        var refused = Should.Throw<InvalidOperationException>(sut.Validate);

        // Assert
        refused.Message.ShouldContain("Keys:1 " + expected);
        if (key.Length > 0)
        {
            refused.Message.ShouldNotContain(key);
        }
    }

    [Fact]
    public void Bind_ShouldReadTheKeysByTheirIds()
    {
        // Arrange: as a settings file, an environment variable or a vault provider gives them.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Nightingale:MasterKey:ActiveId"] = "2",
                ["Nightingale:MasterKey:Keys:1"] = "first",
                ["Nightingale:MasterKey:Keys:2"] = "second",
            })
            .Build();
        var sut = new TestOptions();

        // Act
        configuration.GetSection(NightingaleOptionsBase.SectionName).Bind(sut);

        // Assert
        sut.MasterKey.ActiveId.ShouldBe(2);
        sut.MasterKey.Keys.ShouldBe(new Dictionary<int, string> { [1] = "first", [2] = "second" });
    }

    private sealed class TestOptions : NightingaleOptionsBase
    {
    }
}
