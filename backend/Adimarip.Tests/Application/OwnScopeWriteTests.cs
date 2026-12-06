using Adimarip.Application.Access;
using Adimarip.Application.Delivery;
using Adimarip.Application.Notices;
using Adimarip.Domain.Access;
using Adimarip.Domain.Common;
using Adimarip.Domain.Notices;
using Adimarip.Tests.Fakes;
using Xunit;

namespace Adimarip.Tests.Application;

/// <summary>
/// Кастомная роль с областью «свои» не должна менять чужие оповещения:
/// изменяющие операции фильтруются так же, как чтение (чужое — 404).
/// </summary>
public sealed class OwnScopeWriteTests
{
    private readonly InMemoryStore _store = new();
    private readonly FixedClock _clock = new(TestData.Now);

    private static readonly UserAccess OwnScopeWriter = new("worker", "worker", "OwnWriter", "Свои с правом изменения",
        new HashSet<Permission>
        {
            Permission.NoticesReadOwn, Permission.NoticesChangeStatus, Permission.AppealsCreate, Permission.NotificationsSend
        }, RecipientId: 7);

    public OwnScopeWriteTests()
    {
        _store.Notices.Add(TestData.Notice(id: 1, recipientId: 7));
        _store.Notices.Add(TestData.Notice(id: 2, recipientId: 8));
    }

    private INotificationGateway Gateway()
    {
        var senders = DeliveryChannels.All.Select(channel => (IChannelSender)new ScriptedSender(channel));
        return new NotificationGateway(senders, new DeliveryOptions { SimulationEnabled = true, MaxAttempts = 1 }, _clock,
            (_, _) => Task.CompletedTask);
    }

    [Fact]
    public async Task Status_change_is_limited_to_own_notices()
    {
        var service = new NoticeService(_store, _store, _store, _store, _clock);

        var foreign = await service.ChangeStatusAsync(OwnScopeWriter, 2, new ChangeStatusInput("Sent", null), CancellationToken.None);
        var own = await service.ChangeStatusAsync(OwnScopeWriter, 1, new ChangeStatusInput("Sent", null), CancellationToken.None);

        Assert.Equal(ErrorKind.NotFound, foreign.Error!.Kind);
        Assert.Equal(NoticeStatus.Created, _store.Notices[1].CurrentStatus);
        Assert.Equal("Sent", own.Value.CurrentStatus);
    }

    [Fact]
    public async Task Appeal_cannot_be_filed_on_foreign_notice()
    {
        var service = new AppealService(_store, _store, _clock);

        var result = await service.FileAsync(OwnScopeWriter, 2, new AppealInput("Жалоба", "Текст"), CancellationToken.None);

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
        Assert.Empty(_store.Notices[1].Appeals);
    }

    [Fact]
    public async Task Notifications_cannot_be_sent_for_foreign_notices()
    {
        var service = new NotificationService(_store, Gateway(), _store, _clock);

        var single = await service.SendAsync(OwnScopeWriter, 2, new NotifyInput("Email", "a@example.invalid"), CancellationToken.None);
        var bulk = await service.SendBulkAsync(OwnScopeWriter, new BulkNotifyInput([1, 2], "Email", "a@example.invalid"),
            CancellationToken.None);

        Assert.Equal(ErrorKind.NotFound, single.Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, bulk.Error!.Kind);
        Assert.Empty(_store.Notices[1].Notifications);
    }
}
