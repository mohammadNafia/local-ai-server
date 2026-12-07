using System.Globalization;
using Microsoft.Win32;

namespace LocalAiServer.Hub;

/// <summary>
/// The desktop app's sentences in Arabic and English. The language follows Windows (Arabic Windows → Arabic) until the owner picks one with
/// the language button; the choice is remembered per user.
/// </summary>
internal static class T
{
    private const string Key = @"Software\Miles";

    public static string Lang { get; private set; } = Initial();
    public static bool Rtl => Lang == "ar";

    private static string Initial()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            if (k?.GetValue("Language") is "ar" or "en") return (string)k.GetValue("Language")!;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { }
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? "ar" : "en";
    }

    public static void Toggle()
    {
        Lang = Rtl ? "en" : "ar";
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            k.SetValue("Language", Lang);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    public static string Get(string key) => (Rtl ? Ar : En).TryGetValue(key, out var v) ? v : En.GetValueOrDefault(key, key);

    public static string Get(string key, params (string Name, object Value)[] values)
    {
        var s = Get(key);
        foreach (var (n, v) in values) s = s.Replace("{" + n + "}", v.ToString());
        return s;
    }

    private static readonly Dictionary<string, string> En = new()
    {
        ["app.name"] = "Miles",
        ["app.subtitle"] = "This computer runs your private AI. Your phone and other devices use it from anywhere, through the internet.",
        ["lang"] = "العربية",

        ["install.ask"] = "Install Miles on this computer?\n\nYes: install it for you (no administrator rights needed), add it to the Start menu and the desktop, and start it.\nNo: just run it from here this time.",
        ["install.update"] = "Miles is already installed on this computer.\n\nUpdate it with this version? Your models, devices and settings are kept.\n\nYes: update and start.  No: run this copy without installing.",
        ["install.failed"] = "Miles could not be installed, so it will run from this folder this time.",
        ["uninstall.ask"] = "Remove Miles from this computer?",
        ["uninstall.data"] = "Also delete the downloaded AI models, paired devices and chat history?\n\nNo keeps them, so a later install is ready immediately.",
        ["uninstall.doneAll"] = "Miles and all its data were removed.",
        ["uninstall.doneKept"] = "Miles was removed. Your models and settings were kept in {dir}.",

        ["start.failed"] = "Miles could not start:",
        ["start.port"] = "Is another copy already using port 47800?",
        ["running"] = "Miles is already running (see the icon next to the clock).",

        ["step.internet"] = "Internet",
        ["step.model"] = "AI model",
        ["step.devices"] = "Devices",
        ["net.connected"] = "Connected: devices can reach this computer from anywhere.",
        ["net.connecting"] = "Connecting to the Miles cloud…",
        ["net.error"] = "Not connected. Check this computer's internet connection; Miles keeps trying.",
        ["net.off"] = "Internet access is off: only devices on this Wi-Fi can connect.",
        ["model.none"] = "No model yet. Choose one: Miles checks this computer and suggests the right size.",
        ["model.downloading"] = "Downloading {name}: {pct}% ({done} of {total})",
        ["model.verifying"] = "Checking the {name} download…",
        ["model.engine"] = "Installing the AI engine: {pct}%",
        ["model.ready"] = "{name} is running on {where}.",
        ["model.starting"] = "Starting {name}…",
        ["model.stopped"] = "{name} is installed but stopped.",
        ["model.gpu"] = "the graphics card",
        ["tier.fast"] = "Fast",
        ["tier.balanced"] = "Balanced",
        ["tier.best"] = "Best quality",
        ["model.cpu"] = "the processor",
        ["model.busy"] = "  ·  answering {r}, waiting {w}",
        ["devices.none"] = "No devices yet. Connect your phone with the key on the right.",
        ["devices.some"] = "{n} device(s) connected.",

        ["btn.choose"] = "Choose a model",
        ["btn.start"] = "Start AI",
        ["btn.stop"] = "Stop AI",
        ["btn.dashboard"] = "Open dashboard",
        ["btn.newCode"] = "New key",
        ["btn.copy"] = "Copy",
        ["btn.copied"] = "Copied",
        ["btn.approve"] = "Approve",
        ["btn.deny"] = "Deny",

        ["pair.title"] = "Connect your phone",
        ["pair.step1"] = "1. On your phone, open:",
        ["pair.step2"] = "2. Type this pairing key:",
        ["pair.step3"] = "3. Approve the phone here.",
        ["pair.orScan"] = "Or scan with the phone's camera:",
        ["pair.valid"] = "Works once · new key in {m}:{s}",
        ["pair.refreshing"] = "Getting a new key…",
        ["pair.lanHint"] = "Open this address on a device on the same Wi-Fi:",

        ["approvals.title"] = "Waiting for your approval",
        ["approvals.none"] = "No devices are waiting.",
        ["approvals.row"] = "“{name}” ({platform}) wants to use this computer's AI",
        ["approvals.balloonTitle"] = "A device wants to connect",
        ["approvals.balloon"] = "“{name}” is asking to use this computer's AI. Click here to approve.",

        ["tray.show"] = "Show Miles",
        ["tray.dashboard"] = "Open dashboard",
        ["tray.online"] = "Open online dashboard",
        ["tray.copyOnline"] = "Copy online dashboard link (private)",
        ["tray.quit"] = "Quit Miles",
        ["tray.stillRunning"] = "Still running",
        ["tray.stillRunningBody"] = "Miles keeps serving your devices. Right-click the icon next to the clock to quit.",
        ["online.off"] = "Internet access is off. Turn it on in the dashboard: Settings → Internet access.",
        ["online.copied"] = "The private link to manage this computer from anywhere was copied.\n\nKeep it secret: anyone with it can manage this computer.",
    };

    private static readonly Dictionary<string, string> Ar = new()
    {
        ["app.name"] = "مايلز",
        ["app.subtitle"] = "هذا الحاسوب يشغّل ذكاءك الاصطناعي الخاص، وهاتفك وأجهزتك الأخرى تستخدمه من أي مكان عبر الإنترنت.",
        ["lang"] = "English",

        ["install.ask"] = "هل تريد تثبيت مايلز على هذا الحاسوب؟\n\nنعم: يُثبَّت لك (بلا صلاحيات مسؤول)، ويُضاف إلى قائمة ابدأ وسطح المكتب، ثم يبدأ.\nلا: شغّله من هنا هذه المرة فقط.",
        ["install.update"] = "مايلز مثبَّت مسبقاً على هذا الحاسوب.\n\nهل تريد تحديثه بهذه النسخة؟ تبقى نماذجك وأجهزتك وإعداداتك كما هي.\n\nنعم: حدّثه وشغّله.  لا: شغّل هذه النسخة بلا تثبيت.",
        ["install.failed"] = "تعذّر تثبيت مايلز، لذا سيعمل من هذا المجلد هذه المرة.",
        ["uninstall.ask"] = "هل تريد إزالة مايلز من هذا الحاسوب؟",
        ["uninstall.data"] = "هل تحذف أيضاً نماذج الذكاء الاصطناعي المنزَّلة والأجهزة المرتبطة وسجل المحادثات؟\n\n«لا» يُبقيها، فيكون التثبيت القادم جاهزاً فوراً.",
        ["uninstall.doneAll"] = "أُزيل مايلز وكل بياناته.",
        ["uninstall.doneKept"] = "أُزيل مايلز. بقيت نماذجك وإعداداتك في {dir}.",

        ["start.failed"] = "تعذّر تشغيل مايلز:",
        ["start.port"] = "هل توجد نسخة أخرى تستخدم المنفذ 47800؟",
        ["running"] = "مايلز يعمل مسبقاً (انظر الأيقونة بجانب الساعة).",

        ["step.internet"] = "الإنترنت",
        ["step.model"] = "نموذج الذكاء الاصطناعي",
        ["step.devices"] = "الأجهزة",
        ["net.connected"] = "متصل: تستطيع الأجهزة الوصول إلى هذا الحاسوب من أي مكان.",
        ["net.connecting"] = "جارٍ الاتصال بسحابة مايلز…",
        ["net.error"] = "غير متصل. تحقّق من اتصال هذا الحاسوب بالإنترنت؛ مايلز يواصل المحاولة.",
        ["net.off"] = "الوصول عبر الإنترنت متوقف: تتصل فقط الأجهزة الموجودة على شبكة Wi-Fi نفسها.",
        ["model.none"] = "لا يوجد نموذج بعد. اختر واحداً: يفحص مايلز هذا الحاسوب ويقترح الحجم المناسب.",
        ["model.downloading"] = "جارٍ تنزيل {name}: ‏{pct}٪ ({done} من {total})",
        ["model.verifying"] = "جارٍ التحقق من تنزيل {name}…",
        ["model.engine"] = "جارٍ تثبيت محرّك الذكاء الاصطناعي: ‏{pct}٪",
        ["model.ready"] = "{name} يعمل على {where}.",
        ["model.starting"] = "جارٍ تشغيل {name}…",
        ["model.stopped"] = "{name} مثبَّت لكنه متوقف.",
        ["model.gpu"] = "كرت الشاشة",
        ["tier.fast"] = "النموذج السريع",
        ["tier.balanced"] = "النموذج المتوازن",
        ["tier.best"] = "نموذج أفضل جودة",
        ["model.cpu"] = "المعالج",
        ["model.busy"] = "  ·  يجيب {r}، بالانتظار {w}",
        ["devices.none"] = "لا توجد أجهزة بعد. اربط هاتفك بالمفتاح الظاهر بجانبك.",
        ["devices.some"] = "عدد الأجهزة المرتبطة: {n}",

        ["btn.choose"] = "اختر نموذجاً",
        ["btn.start"] = "شغّل الذكاء الاصطناعي",
        ["btn.stop"] = "أوقف الذكاء الاصطناعي",
        ["btn.dashboard"] = "افتح لوحة التحكم",
        ["btn.newCode"] = "مفتاح جديد",
        ["btn.copy"] = "نسخ",
        ["btn.copied"] = "نُسخ",
        ["btn.approve"] = "موافقة",
        ["btn.deny"] = "رفض",

        ["pair.title"] = "اربط هاتفك",
        ["pair.step1"] = "١. على هاتفك افتح:",
        ["pair.step2"] = "٢. اكتب مفتاح الاقتران هذا:",
        ["pair.step3"] = "٣. وافق على الهاتف هنا.",
        ["pair.orScan"] = "أو امسح الرمز بكاميرا الهاتف:",
        ["pair.valid"] = "يعمل مرة واحدة · مفتاح جديد بعد {m}:{s}",
        ["pair.refreshing"] = "جارٍ إنشاء مفتاح جديد…",
        ["pair.lanHint"] = "افتح هذا العنوان على جهاز متصل بشبكة Wi-Fi نفسها:",

        ["approvals.title"] = "بانتظار موافقتك",
        ["approvals.none"] = "لا توجد أجهزة بالانتظار.",
        ["approvals.row"] = "«{name}» ({platform}) يريد استخدام ذكاء هذا الحاسوب",
        ["approvals.balloonTitle"] = "جهاز يريد الاتصال",
        ["approvals.balloon"] = "«{name}» يطلب استخدام ذكاء هذا الحاسوب. اضغط هنا للموافقة.",

        ["tray.show"] = "أظهر مايلز",
        ["tray.dashboard"] = "افتح لوحة التحكم",
        ["tray.online"] = "افتح لوحة التحكم عبر الإنترنت",
        ["tray.copyOnline"] = "انسخ رابط لوحة التحكم عبر الإنترنت (خاص)",
        ["tray.quit"] = "أغلق مايلز",
        ["tray.stillRunning"] = "ما زال يعمل",
        ["tray.stillRunningBody"] = "يواصل مايلز خدمة أجهزتك. انقر بالزر الأيمن على الأيقونة بجانب الساعة لإغلاقه.",
        ["online.off"] = "الوصول عبر الإنترنت متوقف. فعّله من لوحة التحكم: الإعدادات ← الوصول عبر الإنترنت.",
        ["online.copied"] = "نُسخ الرابط الخاص لإدارة هذا الحاسوب من أي مكان.\n\nاحتفظ به سراً: من يملكه يستطيع إدارة هذا الحاسوب.",
    };
}
