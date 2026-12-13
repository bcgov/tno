using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TNO.DAL;
using TNO.DAL.Services;
using TNO.Entities;
using TNO.Test.Core;

namespace TNO.Test.DAL;

/// <summary>
/// Logging in must never change a user's subscriptions.
/// Saving a stale admin user form must be rejected instead of changing subscriptions made after it was loaded.
/// </summary>
public class UserServiceTest : IDisposable
{
    #region Variables
    readonly TestHelper helper = new();
    #endregion

    #region Constructor
    public UserServiceTest()
    {
        helper.Build((services) =>
        {
            services.AddTNOContext("user-service");
            services.AddPrincipalForRole("editor");
            services.AddMockSingleton<ILogger<UserService>>();
            services.AddSingleton<IUserService, UserService>();
        });
    }
    #endregion

    #region Helpers
    /// <summary>
    /// Seed alice, subscribed to report 1 and unsubscribed from report 2.
    /// </summary>
    /// <param name="context"></param>
    /// <returns></returns>
    private static User SeedUser(TNOContext context)
    {
        var owner = new User("owner", "owner@test.com") { Id = 1 };
        var alice = new User("alice", "alice@test.com", "alice-key") { Id = 2, Status = UserStatus.Preapproved };
        context.AddRange(owner, alice);

        var template = new ReportTemplate("template", ReportType.Content, "subject", "body") { Id = 1 };
        context.Add(template);
        context.AddRange(
            new Report(1, "report-1", template.Id, owner.Id),
            new Report(2, "report-2", template.Id, owner.Id),
            new Report(3, "report-3", template.Id, owner.Id));
        context.AddRange(
            new UserReport(alice.Id, 1, true),
            new UserReport(alice.Id, 2, false));
        context.SaveChanges();
        context.ChangeTracker.Clear();
        return alice;
    }

    private static Dictionary<int, UserReport> GetSubscriptions(TNOContext context, int userId)
    {
        context.ChangeTracker.Clear();
        return context.UserReports.Where(ur => ur.UserId == userId).ToDictionary(ur => ur.ReportId);
    }
    #endregion

    #region Methods
    [Fact]
    public void UpdateLoginAndSave_LeavesSubscriptionsUntouched()
    {
        // Arrange
        var service = helper.Provider.GetRequiredService<IUserService>();
        var context = helper.Provider.GetRequiredService<TNOContext>();
        SeedUser(context);

        // Mirror a login: the user is loaded by key and the last login is tracked.
        var user = service.FindByUserKey("alice-key")!;
        var lastLoginOn = DateTime.UtcNow;
        user.LastLoginOn = lastLoginOn;

        // Act
        service.UpdateLoginAndSave(user);
        var subscriptions = GetSubscriptions(context, user.Id);

        // Assert
        Assert.Equal(lastLoginOn, context.Users.Single(u => u.Id == user.Id).LastLoginOn);
        Assert.True(subscriptions[1].IsSubscribed);
        Assert.False(subscriptions[2].IsSubscribed);
        Assert.All(subscriptions.Values, s => Assert.Equal(0, s.Version));
    }

    [Fact]
    public void UpdateLoginAndSave_SavesLoginLocations()
    {
        // Arrange
        var service = helper.Provider.GetRequiredService<IUserService>();
        var context = helper.Provider.GetRequiredService<TNOContext>();
        SeedUser(context);

        // Mirror a login capturing its location in the preferences of the tracked user.
        var user = service.FindByUserKey("alice-key")!;
        user.Preferences = System.Text.Json.JsonDocument.Parse("""{"locations":[{"key":"device-1","ipv4":"10.0.0.1"}]}""");

        // Act
        service.UpdateLoginAndSave(user);
        context.ChangeTracker.Clear();

        // Assert
        var saved = context.Users.Single(u => u.Id == user.Id);
        Assert.Equal("device-1", saved.Preferences.RootElement.GetProperty("locations")[0].GetProperty("key").GetString());
    }

    [Fact]
    public void UpdateAccountAndSave_LeavesSubscriptionsUntouched()
    {
        // Arrange
        var service = helper.Provider.GetRequiredService<IUserService>();
        var context = helper.Provider.GetRequiredService<TNOContext>();
        SeedUser(context);

        // Mirror activating a preapproved account on its first login.
        var user = service.FindByEmail("alice@test.com").Single();
        user.Status = UserStatus.Approved;
        user.Roles = "[subscriber]";

        // Act
        service.UpdateAccountAndSave(user);
        var subscriptions = GetSubscriptions(context, user.Id);

        // Assert
        var saved = context.Users.Single(u => u.Id == user.Id);
        Assert.Equal(UserStatus.Approved, saved.Status);
        Assert.Equal("[subscriber]", saved.Roles);
        Assert.True(subscriptions[1].IsSubscribed);
        Assert.False(subscriptions[2].IsSubscribed);
        Assert.All(subscriptions.Values, s => Assert.Equal(0, s.Version));
    }

    [Fact]
    public void UpdateAndSave_StaleSubscription_ThrowsConcurrencyAndDoesNotResubscribe()
    {
        // Arrange
        var service = helper.Provider.GetRequiredService<IUserService>();
        var context = helper.Provider.GetRequiredService<TNOContext>();
        var alice = SeedUser(context);

        // Alice is unsubscribed from report 1 after the stale form loaded her.
        var subscription = context.UserReports.Single(ur => ur.UserId == alice.Id && ur.ReportId == 1);
        subscription.IsSubscribed = false;
        context.SaveChanges();
        context.ChangeTracker.Clear();

        var stale = new User(alice.Username, alice.Email, alice.Key) { Id = alice.Id };
        stale.ReportSubscriptionsManyToMany.Add(new UserReport(alice.Id, 1, true) { ExpectedVersion = 0 });
        stale.ReportSubscriptionsManyToMany.Add(new UserReport(alice.Id, 2, false) { ExpectedVersion = 0 });

        // Act / Assert
        Assert.Throws<DbUpdateConcurrencyException>(() => service.UpdateAndSave(stale));
        Assert.False(GetSubscriptions(context, alice.Id)[1].IsSubscribed);
    }

    [Fact]
    public void UpdateAndSave_SubscriptionNotLoaded_ThrowsConcurrency()
    {
        // Arrange
        var service = helper.Provider.GetRequiredService<IUserService>();
        var context = helper.Provider.GetRequiredService<TNOContext>();
        var alice = SeedUser(context);

        // The form only loaded report 1, the subscription to report 2 was added after it loaded.
        var stale = new User(alice.Username, alice.Email, alice.Key) { Id = alice.Id };
        stale.ReportSubscriptionsManyToMany.Add(new UserReport(alice.Id, 1, true) { ExpectedVersion = 0 });

        // Act / Assert
        Assert.Throws<DbUpdateConcurrencyException>(() => service.UpdateAndSave(stale));
    }

    [Fact]
    public void UpdateAndSave_CurrentSubscriptions_AppliesSubscribedValues()
    {
        // Arrange
        var service = helper.Provider.GetRequiredService<IUserService>();
        var context = helper.Provider.GetRequiredService<TNOContext>();
        var alice = SeedUser(context);

        // Unsubscribe report 1, leave report 2 unsubscribed, subscribe to report 3.
        var current = new User(alice.Username, alice.Email, alice.Key) { Id = alice.Id };
        current.ReportSubscriptionsManyToMany.Add(new UserReport(alice.Id, 1, false) { ExpectedVersion = 0 });
        current.ReportSubscriptionsManyToMany.Add(new UserReport(alice.Id, 2, false) { ExpectedVersion = 0 });
        current.ReportSubscriptionsManyToMany.Add(new UserReport(alice.Id, 3, true));

        // Act
        service.UpdateAndSave(current);
        var subscriptions = GetSubscriptions(context, alice.Id);

        // Assert
        Assert.Equal(3, subscriptions.Count);
        Assert.False(subscriptions[1].IsSubscribed);
        Assert.False(subscriptions[2].IsSubscribed);
        Assert.True(subscriptions[3].IsSubscribed);
    }

    [Fact]
    public void GetUserReportSubscriptions_IncludesDistributionListWithItsUser()
    {
        // Arrange
        var service = helper.Provider.GetRequiredService<IUserService>();
        var context = helper.Provider.GetRequiredService<TNOContext>();
        var alice = SeedUser(context);

        // Alice is a member of a distribution list subscribed to report 3.
        context.Add(new User("team", "team@test.com", UserAccountType.Distribution) { Id = 10, DisplayName = "Team" });
        context.Add(new UserDistribution(10, alice.Id));
        context.Add(new UserReport(10, 3, true));
        context.SaveChanges();
        context.ChangeTracker.Clear();

        // Act
        var subscriptions = service.GetUserReportSubscriptions(alice.Id).ToDictionary(s => s.ReportId);

        // Assert
        Assert.Equal(alice.Id, subscriptions[1].UserId);
        Assert.Equal(10, subscriptions[3].UserId);
        Assert.Equal("Team", subscriptions[3].User?.DisplayName);
        Assert.Equal(UserAccountType.Distribution, subscriptions[3].User?.AccountType);
    }

    [Fact]
    public void FindById_LoadsOnlyTheRequestedUserWithTheirCollections()
    {
        // Arrange
        var service = helper.Provider.GetRequiredService<IUserService>();
        var context = helper.Provider.GetRequiredService<TNOContext>();
        var alice = SeedUser(context);

        // Both users belong to an organization and have update history.
        context.Add(new Organization(1, "organization"));
        context.AddRange(new UserOrganization(alice.Id, 1), new UserOrganization(1, 1));
        context.AddRange(
            new UserUpdateHistory(1, alice.Id, UserChangeType.AccountType, DateTime.UtcNow, "alice"),
            new UserUpdateHistory(2, 1, UserChangeType.AccountType, DateTime.UtcNow, "owner"));
        context.SaveChanges();
        context.ChangeTracker.Clear();

        // Act
        var user = service.FindById(alice.Id)!;

        // Assert
        Assert.Equal(alice.Id, user.Id);
        Assert.Equal(new[] { 1, 2 }, user.ReportSubscriptionsManyToMany.Select(s => s.ReportId).OrderBy(id => id));
        Assert.All(user.ReportSubscriptionsManyToMany, s => Assert.NotNull(s.Report));
        Assert.Equal("organization", Assert.Single(user.OrganizationsManyToMany).Organization?.Name);
        Assert.Equal("alice", Assert.Single(user.UserUpdateHistory).Value);
        // No other user is loaded alongside the requested one.
        Assert.Equal(new[] { alice.Id }, context.ChangeTracker.Entries<User>().Select(e => e.Entity.Id));
    }

    [Fact]
    public void FindById_WithoutIncludes_LoadsAnUntrackedUserWithoutCollections()
    {
        // Arrange
        var service = helper.Provider.GetRequiredService<IUserService>();
        var context = helper.Provider.GetRequiredService<TNOContext>();
        var alice = SeedUser(context);

        // Act
        var user = service.FindById(alice.Id, null)!;

        // Assert
        Assert.Equal("alice@test.com", user.Email);
        Assert.Empty(user.ReportSubscriptionsManyToMany);
        Assert.Empty(context.ChangeTracker.Entries<User>());
    }

    [Theory]
    [InlineData(ProductType.Report)]
    [InlineData(ProductType.Notification)]
    [InlineData(ProductType.EveningOverview)]
    public void Find_ProductSubscribers_UsesActiveTargetSubscriptions(ProductType type)
    {
        var service = helper.Provider.GetRequiredService<IUserService>();
        var context = helper.Provider.GetRequiredService<TNOContext>();
        SeedUser(context);
        context.Add(new Product(1, "product", type, 1));
        context.AddRange(new User("bob", "bob@test.com") { Id = 3 }, new User("carol", "carol@test.com") { Id = 4 });
        // Alice receives directly, bob has been removed, and carol is awaiting approval.
        context.AddRange(new UserProduct(3, 1), new UserProduct(4, 1, ProductRequestStatus.RequestSubscription));
        if (type == ProductType.Report)
            context.AddRange(new UserReport(3, 1, false), new UserReport(4, 1, false));
        else if (type == ProductType.Notification)
        {
            context.Add(new NotificationTemplate(1, "notification", "subject", "body"));
            context.Add(new Notification(1, "notification", NotificationType.Email, 1));
            context.AddRange(new UserNotification(2, 1, true), new UserNotification(3, 1, false), new UserNotification(4, 1, false));
        }
        else
            context.AddRange(new UserAVOverview(2, AVOverviewTemplateType.Weekend, true), new UserAVOverview(3, AVOverviewTemplateType.Weekend, false), new UserAVOverview(4, AVOverviewTemplateType.Weekend, false));
        context.SaveChanges();
        context.ChangeTracker.Clear();

        var result = service.Find(new TNO.Models.Filters.UserFilter { IsSubscribedToProductId = 1 });
        Assert.Equal(2, Assert.Single(result.Items).Id);
        Assert.Empty(service.Find(new TNO.Models.Filters.UserFilter { IsSubscribedToProductId = 999 }).Items);
    }

    [Fact]
    public void FindById_AndSave_PreservesDistributionMembersWithoutOpeningDetails()
    {
        var service = helper.Provider.GetRequiredService<IUserService>();
        var context = helper.Provider.GetRequiredService<TNOContext>();
        var alice = SeedUser(context);
        context.Add(new User("team", "team@test.com", UserAccountType.Distribution) { Id = 10 });
        context.Add(new UserDistribution(10, alice.Id));
        context.SaveChanges();
        context.ChangeTracker.Clear();

        var loaded = service.FindById(10)!;
        Assert.Equal(alice.Id, Assert.Single(loaded.Distribution).LinkedUser!.Id);
        // Mirror the collections sent by the admin form on a subscription tab.
        var edited = new User(loaded.Username, loaded.Email, UserAccountType.Distribution) { Id = loaded.Id };
        edited.Distribution.AddRange(loaded.Distribution.Select(d => new UserDistribution(loaded.Id, d.LinkedUserId)));
        context.ChangeTracker.Clear();
        var saved = service.UpdateAndSave(edited);

        Assert.Equal(alice.Id, Assert.Single(saved.Distribution).LinkedUser!.Id);
        Assert.Equal(alice.Id, Assert.Single(context.UserDistributions).LinkedUserId);
    }

    [Theory]
    [InlineData(ProductType.Report)]
    [InlineData(ProductType.Notification)]
    [InlineData(ProductType.EveningOverview)]
    public void GetUserProductSubscriptions_UsesActiveTargetsAndPreservesDeliverySource(ProductType type)
    {
        var service = helper.Provider.GetRequiredService<IUserService>();
        var context = helper.Provider.GetRequiredService<TNOContext>();
        var alice = SeedUser(context);
        context.Add(new User("team", "team@test.com", UserAccountType.Distribution) { Id = 10, DisplayName = "Team" });
        context.Add(new UserDistribution(10, alice.Id));
        context.AddRange(new Product(1, "Active", type, 1), new Product(2, "Inactive", type, type == ProductType.EveningOverview ? 0 : 2));
        // An old product request must not turn an inactive or unrelated target into a subscription.
        context.Add(new UserProduct(alice.Id, 2, ProductRequestStatus.RequestSubscription));
        if (type == ProductType.Report)
            context.Add(new UserReport(10, 1, true));
        else if (type == ProductType.Notification)
        {
            context.Add(new NotificationTemplate(1, "template", "subject", "body"));
            context.AddRange(new Notification(1, "Active", NotificationType.Email, 1), new Notification(2, "Inactive", NotificationType.Email, 1));
            context.AddRange(new UserNotification(alice.Id, 1, true), new UserNotification(10, 1, true), new UserNotification(alice.Id, 2, false));
        }
        else
            context.AddRange(new UserAVOverview(alice.Id, AVOverviewTemplateType.Weekend, true),
                new UserAVOverview(10, AVOverviewTemplateType.Weekend, true),
                new UserAVOverview(alice.Id, AVOverviewTemplateType.Weekday, false));
        context.SaveChanges();
        context.ChangeTracker.Clear();

        var subscriptions = service.GetUserProductSubscriptions(alice.Id).ToArray();

        Assert.Equal(2, subscriptions.Length);
        Assert.All(subscriptions, s => Assert.Equal(1, s.ProductId));
        Assert.Equal(new[] { alice.Id, 10 }, subscriptions.Select(s => s.UserId).OrderBy(id => id));
        Assert.Equal("Team", subscriptions.Single(s => s.UserId == 10).User!.DisplayName);
        Assert.All(subscriptions, s => Assert.NotEqual(default, s.CreatedOn));
        Assert.Empty(context.ChangeTracker.Entries<UserProduct>());
        context.SaveChanges();
        Assert.Single(context.UserProducts);

        // Removing a distribution-list membership removes that delivery source from the view.
        context.Remove(context.UserDistributions.Single());
        context.SaveChanges();
        Assert.Equal(alice.Id, Assert.Single(service.GetUserProductSubscriptions(alice.Id)).UserId);
    }

    [Fact]
    public void GetUserNotificationSubscriptions_ExcludesUnsubscribedAndIncludesDistributionSource()
    {
        var service = helper.Provider.GetRequiredService<IUserService>();
        var context = helper.Provider.GetRequiredService<TNOContext>();
        var alice = SeedUser(context);
        context.Add(new User("team", "team@test.com", UserAccountType.Distribution) { Id = 10, DisplayName = "Team" });
        context.Add(new UserDistribution(10, alice.Id));
        context.Add(new NotificationTemplate(1, "template", "subject", "body"));
        context.AddRange(new Notification(1, "Direct", NotificationType.Email, 1),
            new Notification(2, "Team", NotificationType.Email, 1),
            new Notification(3, "Removed", NotificationType.Email, 1));
        context.AddRange(new UserNotification(alice.Id, 1, true), new UserNotification(10, 2, true),
            new UserNotification(alice.Id, 3, false));
        context.SaveChanges();
        context.ChangeTracker.Clear();

        var subscriptions = service.GetUserNotificationSubscriptions(alice.Id).ToArray();

        Assert.Equal(2, subscriptions.Length);
        Assert.Equal(alice.Id, subscriptions.Single(s => s.NotificationId == 1).UserId);
        Assert.Equal("Team", subscriptions.Single(s => s.NotificationId == 2).User!.DisplayName);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        var context = helper.Provider.GetRequiredService<TNOContext>();
        context.EnsureDeleted();
        context.Dispose();
    }
    #endregion
}
