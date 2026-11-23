using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;

namespace TranslatorProxy.Notify;

public sealed class FcmPushSender : IPushSender
{
    const string AppName = "robot-push";
    static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(10);
    readonly FirebaseMessaging _messaging;

    public FcmPushSender(string credentialsPath)
    {
        var app = FirebaseApp.GetInstance(AppName)
            ?? FirebaseApp.Create(new FirebaseAdmin.AppOptions { Credential = CredentialFactory.FromFile<ServiceAccountCredential>(credentialsPath).ToGoogleCredential() }, AppName);
        _messaging = FirebaseMessaging.GetMessaging(app);
    }

    public async Task SendAsync(string topic, string title, string body, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(SendTimeout);
        await _messaging.SendAsync(new Message
        {
            Topic = topic,
            Notification = new Notification { Title = title, Body = body },
            Apns = new ApnsConfig { Aps = new Aps { Sound = "default" } },
        }, cts.Token);
    }
}
