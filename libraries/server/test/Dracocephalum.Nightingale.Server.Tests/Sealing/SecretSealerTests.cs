using System.Text;
using Dracocephalum.Nightingale.Server.Sealing;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests.Sealing;

public sealed class SecretSealerTests
{
    private const string Purpose = "connection";

    private static readonly SealBinding Binding = new("Store", "Connection", new Guid("0f8fad5b-d9cb-469f-a165-70867728950e"));
    private static readonly byte[] Secret = Encoding.UTF8.GetBytes("Server=db;Database=orders");

    [Fact]
    public void Open_ShouldGiveBackWhatWasSealed()
    {
        // Arrange
        var sut = Sealer(active: 1, 1);
        var sealedSecret = sut.Seal(Purpose, Binding, Secret);

        // Act
        var opened = sut.Open(Purpose, Binding, sealedSecret);

        // Assert
        opened.ShouldBe(Secret);
    }

    [Fact]
    public void Seal_ShouldNotCarryTheSecretInTheClear_AndShouldDifferEachTime()
    {
        // Arrange
        var sut = Sealer(active: 1, 1);

        // Act
        var first = sut.Seal(Purpose, Binding, Secret);
        var second = sut.Seal(Purpose, Binding, Secret);

        // Assert
        first.AsSpan().IndexOf(Secret).ShouldBe(-1);
        first.ShouldNotBe(second);
    }

    [Fact]
    public void Seal_WhenTheSecretIsEmpty_ShouldSealAndOpenIt()
    {
        // Arrange
        var sut = Sealer(active: 1, 1);

        // Act
        var opened = sut.Open(Purpose, Binding, sut.Seal(Purpose, Binding, []));

        // Assert
        opened.ShouldBeEmpty();
    }

    [Fact]
    public void Seal_WhenNoKeyIsConfigured_ShouldRefuse()
    {
        // Arrange
        var sut = new SecretSealer(new NightingaleOptionsBase.MasterKeyOptions());

        // Act & Assert
        Should.Throw<SealedSecretException>(() => sut.Seal(Purpose, Binding, Secret)).Failure.ShouldBe(SealedSecretFailure.NoKeyConfigured);
    }

    [Theory]
    [InlineData("Tenant", "Connection", "0f8fad5b-d9cb-469f-a165-70867728950e")]
    [InlineData("Store", "ReadOnlyConnection", "0f8fad5b-d9cb-469f-a165-70867728950e")]
    [InlineData("Store", "Connection", "7c9e6679-7425-40de-944b-e07fc1f90ae7")]
    [InlineData("StoreC", "onnection", "0f8fad5b-d9cb-469f-a165-70867728950e")]
    public void Open_WhenTheSealedSecretIsReadFromAnotherPlace_ShouldRefuse(string table, string column, string row)
    {
        // Arrange: the last case moves a letter between the two names, which the lengths written with them tell apart.
        var sut = Sealer(active: 1, 1);
        var sealedSecret = sut.Seal(Purpose, Binding, Secret);

        // Act & Assert
        Should.Throw<SealedSecretException>(() => sut.Open(Purpose, new SealBinding(table, column, new Guid(row)), sealedSecret)).Failure.ShouldBe(SealedSecretFailure.NotAuthentic);
    }

    [Fact]
    public void Open_WhenAskedForAnotherPurpose_ShouldRefuse()
    {
        // Arrange
        var sut = Sealer(active: 1, 1);
        var sealedSecret = sut.Seal(Purpose, Binding, Secret);

        // Act & Assert
        Should.Throw<SealedSecretException>(() => sut.Open("token", Binding, sealedSecret)).Failure.ShouldBe(SealedSecretFailure.NotAuthentic);
    }

    [Fact]
    public void Open_WhenAnyByteWasChanged_ShouldRefuse()
    {
        // Arrange
        var sut = Sealer(active: 1, 1);
        var sealedSecret = sut.Seal(Purpose, Binding, Secret);

        // Act
        var opened = new List<int>();
        for (var i = 0; i < sealedSecret.Length; i++)
        {
            var changed = (byte[])sealedSecret.Clone();
            changed[i] ^= 0x01;
            try
            {
                sut.Open(Purpose, Binding, changed);
                opened.Add(i);
            }
            catch (SealedSecretException)
            {
                // Refused, by whichever check met the change first.
            }
        }

        // Assert
        opened.ShouldBeEmpty();
    }

    [Fact]
    public void Open_WhenTheKeyOfItsIdIsNotConfigured_ShouldRefuseNamingTheKey()
    {
        // Arrange
        var sealedSecret = Sealer(active: 2, 1, 2).Seal(Purpose, Binding, Secret);
        var sut = Sealer(active: 1, 1);

        // Act & Assert
        var refused = Should.Throw<SealedSecretException>(() => sut.Open(Purpose, Binding, sealedSecret));
        (refused.Failure, refused.KeyId).ShouldBe((SealedSecretFailure.UnknownKey, 2));
    }

    [Fact]
    public void Open_WhenAnotherKeyIsConfiguredUnderItsId_ShouldRefuse()
    {
        // Arrange
        var sealedSecret = Sealer(active: 1, 1).Seal(Purpose, Binding, Secret);
        var sut = new SecretSealer(new NightingaleOptionsBase.MasterKeyOptions { ActiveId = 1, Keys = { [1] = Key(9) } });

        // Act & Assert
        Should.Throw<SealedSecretException>(() => sut.Open(Purpose, Binding, sealedSecret)).Failure.ShouldBe(SealedSecretFailure.NotAuthentic);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    public void Open_WhenTheSealedSecretIsTooShort_ShouldRefuse(int length)
    {
        // Arrange
        var sut = Sealer(active: 1, 1);

        // Act & Assert
        Should.Throw<SealedSecretException>(() => sut.Open(Purpose, Binding, new byte[length])).Failure.ShouldBe(SealedSecretFailure.UnknownFormat);
    }

    [Fact]
    public void Open_WhenTheFormatIsNotKnown_ShouldRefuse()
    {
        // Arrange
        var sut = Sealer(active: 1, 1);
        var sealedSecret = sut.Seal(Purpose, Binding, Secret);
        sealedSecret[0] = 2;

        // Act & Assert
        Should.Throw<SealedSecretException>(() => sut.Open(Purpose, Binding, sealedSecret)).Failure.ShouldBe(SealedSecretFailure.UnknownFormat);
    }

    [Fact]
    public void Open_AfterAnotherKeyIsMadeActive_ShouldStillOpenWhatTheOldOneSealed()
    {
        // Arrange
        var sealedSecret = Sealer(active: 1, 1).Seal(Purpose, Binding, Secret);
        var sut = Sealer(active: 2, 1, 2);

        // Act
        var opened = sut.Open(Purpose, Binding, sealedSecret);

        // Assert
        opened.ShouldBe(Secret);
        sut.IsSealedUnderActiveKey(sealedSecret).ShouldBeFalse();
        sut.IsSealedUnderActiveKey(sut.Seal(Purpose, Binding, opened)).ShouldBeTrue();
    }

    [Fact]
    public void Open_ShouldOpenASecretSealedWhenTheFormatWasFirstWritten()
    {
        // Arrange: sealed once by the first version, under the test key of seed 1. What a table
        // holds was sealed by some earlier version, so a change that stops this opening needs a
        // new format byte and the old one still read.
        var earlier = Convert.FromBase64String("AQAAAAGRlfXiCOM4BMsDXLYNDhCFvl5bnJVXwp/kUwAzZ8E1PPnfRa8IgDD6FSLzNxhg+sSBW+eBzw==");
        var sut = Sealer(active: 1, 1);

        // Act
        var opened = sut.Open(Purpose, Binding, earlier);

        // Assert
        opened.ShouldBe(Secret);
    }

    [Fact]
    public void Message_ShouldNeverShowAKey()
    {
        // Arrange
        var sealedSecret = Sealer(active: 1, 1).Seal(Purpose, Binding, Secret);
        var sut = new SecretSealer(new NightingaleOptionsBase.MasterKeyOptions { ActiveId = 1, Keys = { [1] = Key(9) } });

        // Act
        var refused = Should.Throw<SealedSecretException>(() => sut.Open(Purpose, Binding, sealedSecret));

        // Assert
        refused.ToString().ShouldNotContain(Key(9));
    }

    private static SecretSealer Sealer(int active, params int[] ids)
    {
        var options = new NightingaleOptionsBase.MasterKeyOptions { ActiveId = active };
        foreach (var id in ids)
        {
            options.Keys[id] = Key(id);
        }

        return new SecretSealer(options);
    }

    // A key for a test, made from its seed so that none is written here.
    private static string Key(int seed) =>
        Convert.ToBase64String(Enumerable.Range(seed, NightingaleOptionsBase.MasterKeyOptions.MinimumKeyLength).Select(value => (byte)value).ToArray());
}
