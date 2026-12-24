// Arabic for text the page does not write itself: built-in catalog names and messages from the host.
// Text written by the page stays next to its English, as tr("…", "…").
(function () {
  "use strict";

  const EL = (window.EL = window.EL || { views: {}, settings: {} });

  // one, two, 3–10, 11–99, whole hundreds
  const NOUNS = {
    entry: ["عنصر واحد", "عنصران", "عناصر", "عنصراً", "عنصر"],
    app: ["تطبيق واحد", "تطبيقان", "تطبيقات", "تطبيقاً", "تطبيق"],
    program: ["برنامج واحد", "برنامجان", "برامج", "برنامجاً", "برنامج"],
    shortcut: ["اختصار واحد", "اختصاران", "اختصارات", "اختصاراً", "اختصار"],
    action: ["إجراء واحد", "إجراءان", "إجراءات", "إجراءً", "إجراء"],
    game: ["لعبة واحدة", "لعبتان", "ألعاب", "لعبة", "لعبة"],
    window: ["نافذة واحدة", "نافذتان", "نوافذ", "نافذة", "نافذة"],
    day: ["يوم واحد", "يومان", "أيام", "يوماً", "يوم"],
    update: ["تحديث واحد", "تحديثان", "تحديثات", "تحديثاً", "تحديث"],
    package: ["حزمة واحدة", "حزمتان", "حزم", "حزمة", "حزمة"],
    file: ["ملف واحد", "ملفان", "ملفات", "ملفاً", "ملف"],
    model: ["نموذج واحد", "نموذجان", "نماذج", "نموذجاً", "نموذج"],
  };

  // "after" is for a count that follows a verb, preposition or noun: "تم نقل اختصارين".
  function arCount(n, noun, after) {
    n = Number(n) || 0;
    const f = NOUNS[noun], r = n % 100;
    if (n === 1) return f[0];
    if (n === 2) return after ? f[1].replace(/ان$/, "ين") : f[1];
    return `${n} ${r >= 3 && r <= 10 ? f[2] : r >= 11 ? f[3] : f[4]}`;
  }

  const TEXT = {
    // categories
    ...Object.fromEntries(CATEGORIES.map((c) => [c.id, c.ar])),
    Folders: "المجلدات", Workspaces: "مساحات العمل", Accounts: "الحسابات", Inbox: "الوارد", Web: "الويب", "Steam accounts": "حسابات Steam",
    // until 2.1.1; still there if the user put something in them
    "Local AI": "ذكاء محلي", Content: "صناعة المحتوى", Dev: "تطوير", Microsoft: "Microsoft", System: "النظام", Network: "الشبكة", Productivity: "الإنتاجية", Apps: "التطبيقات",
    // focus profiles
    Study: "الدراسة", Gaming: "اللعب", Work: "العمل",
    // notes and names of the starter catalog
    "local LLM runtime": "تشغيل نماذج الذكاء محلياً", "local LLM GUI": "واجهة لنماذج الذكاء المحلية", "image generation · localhost:8188": "توليد الصور · localhost:8188",
    "recording / streaming": "تسجيل وبث", "audio editor": "محرر صوت", "image editor": "محرر صور", "AI image upscaler": "تكبير الصور بالذكاء الاصطناعي",
    "screenshot / capture": "لقطات الشاشة", editor: "محرر أكواد", "instant file search": "بحث فوري في الملفات", "utility suite": "مجموعة أدوات",
    "text editor": "محرر نصوص", "archive manager": "إدارة الملفات المضغوطة", "task manager+": "مدير مهام متقدم", "disk space": "مساحة القرص",
    "disk health": "صحة القرص", "notes & knowledge base": "ملاحظات وقاعدة معرفة", "password manager": "مدير كلمات المرور",
    downloads: "التنزيلات", documents: "المستندات", Downloads: "التنزيلات", Documents: "المستندات", "AI stack": "حزمة الذكاء",
    // colours
    amber: "كهرماني", orange: "برتقالي", rose: "وردي داكن", pink: "وردي", violet: "بنفسجي", blue: "أزرق", cyan: "سماوي", teal: "فيروزي", green: "أخضر", lime: "ليموني", sand: "رملي",
    // modules and providers
    Services: "الخدمات", "Program scanner": "فاحص البرامج", "Workspace onboarding": "إعداد مساحة العمل", "Setup Updater": "تحديث البرامج", "AI Hub": "مركز الذكاء", "Games shelf": "رف الألعاب", "GPU monitor": "مراقبة معالج الرسومات", "File search": "البحث في الملفات",
    "Local (Ollama)": "محلي (Ollama)", active: "نشط", off: "متوقف", degraded: "يعمل جزئياً",
    // quick actions: groups, names, notes
    Session: "الجلسة", Sound: "الصوت", "Clean up": "التنظيف", Tools: "الأدوات", Radios: "الاتصالات اللاسلكية", Settings: "الإعدادات", Power: "الطاقة", Layouts: "التخطيطات",
    "Lock PC": "قفل الجهاز", Sleep: "السكون", "put the PC to sleep": "إدخال الجهاز في وضع السكون",
    "Turn display off": "إطفاء الشاشة", "monitor off, PC keeps running": "تنطفئ الشاشة ويبقى الجهاز يعمل",
    "Restart PC": "إعادة تشغيل الجهاز", "Shut down PC": "إيقاف تشغيل الجهاز", "in 10 seconds — cancel with: shutdown /a": "خلال 10 ثوانٍ — للإلغاء: shutdown /a",
    "Mute / unmute": "كتم الصوت أو إعادته", "system volume": "صوت النظام", "Volume up": "رفع الصوت", "Volume down": "خفض الصوت", "+2 steps": "بمقدار درجتين", "−2 steps": "بمقدار درجتين",
    "Play / pause media": "تشغيل الوسائط أو إيقافها مؤقتاً", "whatever is playing": "ما يعمل حالياً", "Next track": "المقطع التالي", "Previous track": "المقطع السابق",
    "Empty Recycle Bin": "إفراغ سلة المحذوفات", "permanently deletes what's in it": "يحذف محتوياتها نهائياً",
    "Restart Explorer": "إعادة تشغيل المستكشف", "fixes a frozen taskbar / desktop": "يصلح تجمّد شريط المهام أو سطح المكتب",
    "Task Manager": "مدير المهام", "Screenshot (snipping)": "لقطة شاشة (أداة القص)",
    "Toggle Wi-Fi": "تشغيل Wi-Fi أو إيقافه", "turns the radio on/off — cuts your connection": "يشغّله أو يوقفه — وقد يقطع اتصالك",
    "Toggle Bluetooth": "تشغيل Bluetooth أو إيقافه", "turns the radio on/off": "يشغّله أو يوقفه",
    "opens Windows Settings": "يفتح إعدادات Windows", "Display settings": "إعدادات الشاشة", "Sound settings": "إعدادات الصوت", "Bluetooth & devices": "Bluetooth والأجهزة",
    "Wi-Fi settings": "إعدادات Wi-Fi", "Windows Update": "تحديثات Windows", "Installed apps": "التطبيقات المثبتة", "Startup apps": "تطبيقات بدء التشغيل", "Night light": "الإضاءة الليلية",
    Storage: "التخزين", "Default apps": "التطبيقات الافتراضية", "Power & battery": "الطاقة والبطارية", "Game Mode": "وضع اللعب",
    "active now": "مفعّلة الآن", "switch to this plan": "التبديل إلى هذه الخطة",
    "Balanced": "متوازن", "High performance": "أداء عالٍ", "Power saver": "توفير الطاقة", "Ultimate Performance": "الأداء الأقصى",
    "Update setup…": "تحديث البرامج…", "Scan & update apps, runtimes, and tools": "فحص التطبيقات والأدوات وتحديثها",
    "Windows Update Shield": "درع تحديث Windows", "Inspect WU policies, mode & revert": "عرض سياسات التحديث ووضعها والتراجع عنها",
    "Check for Windows updates": "البحث عن تحديثات Windows", "Shows what is pending, then you choose": "يعرض المعلّق منها ثم تختار أنت",
    // results of quick actions
    "Locked.": "تم القفل.", "Sleeping…": "جارٍ الدخول في السكون…", "Sleep failed (hibernation settings?).": "تعذّر الدخول في السكون (راجع إعدادات الإسبات).", "Display off.": "انطفأت الشاشة.",
    "Restarting in 10 s — run  shutdown /a  to cancel.": "سيُعاد التشغيل خلال 10 ثوانٍ — للإلغاء شغّل shutdown /a", "Shutting down in 10 s — run  shutdown /a  to cancel.": "سيتوقف الجهاز خلال 10 ثوانٍ — للإلغاء شغّل shutdown /a",
    "Mute toggled.": "تم تبديل كتم الصوت.", "Volume up.": "ارتفع الصوت.", "Volume down.": "انخفض الصوت.", "Play / pause.": "تشغيل أو إيقاف مؤقت.", "Next track.": "المقطع التالي.", "Previous track.": "المقطع السابق.",
    "Recycle Bin emptied.": "تم إفراغ سلة المحذوفات.", "Couldn't empty it (already empty?).": "تعذّر إفراغها (ربما هي فارغة).", "Explorer restarted.": "أُعيد تشغيل المستكشف.",
    "Task Manager.": "مدير المهام.", "Snipping…": "جارٍ القص…", "Unknown action.": "إجراء غير معروف.", "Bad power plan id.": "معرّف خطة الطاقة غير صالح.", "Power plan switched.": "تم تبديل خطة الطاقة.",
    "Taskbar restored.": "تمت استعادة شريط المهام.", "Windows denied radio access.": "رفض Windows الوصول إلى الاتصال اللاسلكي.",
    // launching and files
    "Unknown entry.": "عنصر غير معروف.", "Cancelled.": "تم الإلغاء.", "This group has no items yet.": "لا توجد عناصر في هذه المجموعة بعد.",
    "The app this action points to was removed.": "حُذف التطبيق الذي يشير إليه هذا الإجراء.", "That location doesn't exist anymore.": "لم يعد هذا الموقع موجوداً.",
    "File search is off in Settings.": "البحث في الملفات متوقف من الإعدادات.", "Blocked unsupported external URL.": "تم حظر رابط خارجي غير مدعوم.",
    "New shortcut on the desktop. Settings → Tidy desktop moves it in.": "اختصار جديد على سطح المكتب. انقله من الإعدادات ← تنظيم سطح المكتب.",
    "No terminal handoff provider is configured.": "لا يوجد مزود مُعدّ للمتابعة في الطرفية.",
    "Saved layout was not found.": "لم يُعثر على التخطيط المحفوظ.", "No update is pending.": "لا يوجد تحديث معلّق.",
    "Profile exported (settings, theme, keymap, layouts & focus profiles only).": "تم تصدير الملف الشخصي (الإعدادات والسمة والاختصارات والتخطيطات وملفات التركيز فقط).",
    "Catalog exported.": "تم تصدير الفهرس.", "That file isn't a launcher catalog.": "هذا الملف ليس فهرساً للمشغّل.",
    "Ollama isn't running. Start Ollama and ask again.": "Ollama لا يعمل. شغّله ثم اسأل من جديد.",
    "Programs are being updated. Elauncher can restart when that is done.": "يجري تحديث البرامج. يمكن إعادة تشغيل Elauncher عند اكتمال ذلك.",
    "The feed has no checksum, so the installer will not run.": "لا يحتوي مصدر التحديث على رمز تحقق، لذا لن يعمل المثبّت.",
    "The installer's checksum doesn't match the feed, so it was deleted.": "لا يطابق المثبّت رمز التحقق، لذا حُذف.",
    "The download stopped answering.": "توقّف التنزيل عن الاستجابة.",
    "The connection was lost. The download will go on from here.": "انقطع الاتصال. سيُستأنف التنزيل من حيث توقف.",
    "The downloaded update is no longer there or was changed. Download it again.": "لم يعد التحديث المنزّل موجوداً أو أنه تغيّر. نزّله من جديد.",
    "The downloaded update was changed. Download it again.": "تغيّر التحديث المنزّل. نزّله من جديد.",
    "There is not enough free space to install the update.": "لا توجد مساحة كافية لتثبيت التحديث.",
    "CLI tool": "أداة سطر أوامر", Repository: "مستودع",
    // services
    running: "يعمل", "not running": "لا يعمل", "paused on purpose": "موقوف عمداً", present: "موجود", missing: "مفقود", "task not registered": "المهمة غير مسجلة", disabled: "معطّلة",
    "Pack not found.": "لم يُعثر على الحزمة.", "Active pack not found.": "لم يُعثر على حزمة نشطة.", "Service not found.": "لم يُعثر على الخدمة.", "That service has no such control.": "لا تدعم هذه الخدمة هذا الإجراء.",
    // updates
    "An update run is already in progress.": "توجد عملية تحديث جارية بالفعل.", "No update batch is currently running.": "لا توجد عملية تحديث جارية.", "No eligible updates selected.": "لم تُحدد تحديثات قابلة للتثبيت.",
    "Staying on Windows — automatic restarts stay blocked for 2 minutes.": "لن يُعاد التشغيل — تبقى إعادة التشغيل التلقائية محظورة لمدة دقيقتين.", "Restart shield turned off.": "تم إيقاف درع إعادة التشغيل.",
    "Enter a package ID or app name to blocklist.": "أدخل معرّف الحزمة أو اسم التطبيق لحظره.",
    "Revo Uninstaller was not found on this PC.": "لم يُعثر على Revo Uninstaller في هذا الجهاز.", "Opened Revo Uninstaller (app name copied to clipboard).": "تم فتح Revo Uninstaller ونُسخ اسم التطبيق.",
    "Startup entry no longer exists.": "لم يعد عنصر بدء التشغيل موجوداً.", "Endpoint URL is required.": "رابط الخادم مطلوب.", "Endpoint must be an http:// or https:// URL.": "يجب أن يبدأ الرابط بـ http:// أو https://",
    Unknown: "غير معروف", unknown: "غير معروف", major: "إصدار رئيسي", "dev-runtime": "بيئة تطوير", "reboot-likely": "قد يتطلب إعادة تشغيل", "app-running": "التطبيق مفتوح", "uv tools": "أدوات uv",
    "pip (global, off by default)": "pip (عام، متوقف افتراضياً)",
    // credits
    "Freeware / MIT CLI client": "برنامج مجاني / عميل سطر أوامر برخصة MIT", "External system CLI / COM integration": "أداة نظام خارجية / تكامل COM", "External CLI (user-installed)": "أداة خارجية (يثبّتها المستخدم)",
    "External CLI (MIT, user-installed)": "أداة خارجية (MIT، يثبّتها المستخدم)", "External CLIs (user-installed)": "أدوات خارجية (يثبّتها المستخدم)", "External Python tools (user-installed)": "أدوات Python خارجية (يثبّتها المستخدم)",
    "External Rust tools (MIT/Apache-2.0)": "أدوات Rust خارجية (MIT/Apache-2.0)", "External CLI (GPL-3.0, user-installed)": "أداة خارجية (GPL-3.0، يثبّتها المستخدم)",
    "Optional shortcut to user-installed app (no Revo code bundled)": "اختصار اختياري لتطبيق يثبّته المستخدم (دون تضمين أي شيفرة من Revo)", "Local game library & protocol integration": "تكامل مع مكتبة الألعاب المحلية وبروتوكولها",
    "Optional external CLIs / endpoints": "أدوات وخوادم خارجية اختيارية",
    // Windows Update Shield
    "Full Disable (Windows reverted this)": "تعطيل كامل (تراجع عنه Windows)", "Full Disable": "تعطيل كامل", "Full Disable (set outside the launcher)": "تعطيل كامل (ضُبط من خارج المشغّل)",
    "Manual-Only": "يدوي فقط", "Manual-Only (set outside the launcher)": "يدوي فقط (ضُبط من خارج المشغّل)", "Windows Default": "افتراضي Windows", "Custom (set outside the launcher)": "مخصص (ضُبط من خارج المشغّل)",
    "Windows Home (EditionID=Core) may ignore some Windows Update policies. The launcher reports what is set and what actually happened in the event log.": "قد يتجاهل Windows Home (EditionID=Core) بعض سياسات التحديث. يعرض المشغّل ما هو مضبوط وما حدث فعلاً في سجل الأحداث.",
    "No recent WindowsUpdateClient download events (ID 44) found.": "لا توجد عمليات تنزيل حديثة في سجل WindowsUpdateClient (المعرّف 44).",
    "Exclude driver updates from Windows Update quality updates": "استبعاد تحديثات التعريفات من تحديثات الجودة", "Disable automatic updates (1 = disabled, 0 = enabled)": "تعطيل التحديث التلقائي (1 = معطّل، 0 = مفعّل)",
    "Automatic Updates option (2 = notify for download and auto install)": "خيار التحديث التلقائي (2 = إشعار قبل التنزيل والتثبيت)", "Prevent automatic reboot while a user is signed in": "منع إعادة التشغيل التلقائية أثناء تسجيل دخول المستخدم",
    "Defer quality updates (Pro/Enterprise WUfB policy)": "تأجيل تحديثات الجودة (سياسة إصدارات Pro وEnterprise)", "Quality update deferral period in days": "مدة تأجيل تحديثات الجودة بالأيام",
    "Defer feature updates (Pro/Enterprise WUfB policy)": "تأجيل تحديثات الميزات (سياسة إصدارات Pro وEnterprise)", "Feature update deferral period in days": "مدة تأجيل تحديثات الميزات بالأيام",
    "Target Windows release version": "إصدار Windows المستهدف", "Target release version string": "نص الإصدار المستهدف", "Target Windows product version": "إصدار منتج Windows المستهدف",
    "Preview builds management policy": "سياسة إدارة الإصدارات التجريبية", "Preview builds policy level": "مستوى سياسة الإصدارات التجريبية",
    "Auto-restart notification setting": "إعداد إشعار إعادة التشغيل التلقائية", "Update notification level": "مستوى إشعارات التحديث", "Wake for scheduled updates": "إيقاظ الجهاز للتحديثات المجدولة",
    "Do not default shutdown button to Install Updates": "عدم جعل زر إيقاف التشغيل يثبّت التحديثات", "External policy value (managed outside launcher)": "قيمة سياسة خارجية (تُدار من خارج المشغّل)",
    "WU Shield not initialized.": "درع تحديث Windows غير جاهز.", "No valid snapshot found to restore.": "لا توجد لقطة صالحة للاستعادة.", "UAC elevation was cancelled.": "أُلغيت صلاحية المسؤول.", "Completed.": "اكتمل.",
    "MpCmdRun.exe not found.": "لم يُعثر على MpCmdRun.exe.", "Failed to start MpCmdRun.exe.": "تعذّر تشغيل MpCmdRun.exe.",
    // clean uninstall
    "Install folder": "مجلد التثبيت", "Uninstall registry key": "مفتاح الإزالة في السجل", "Orphaned Uninstall registry key": "مفتاح إزالة يتيم في السجل",
    "Moved to Recycle Bin.": "نُقل إلى سلة المحذوفات.", "Already removed.": "أُزيل من قبل.", "Registry key deleted.": "حُذف مفتاح السجل.", "Startup registry entry removed.": "أُزيل عنصر بدء التشغيل.",
    "Scheduled task removed.": "أُزيلت المهمة المجدولة.", "Registry key already absent.": "مفتاح السجل غير موجود أصلاً.",
    "Removed, but Windows does not show it in the Recycle Bin.": "أُزيل، لكن Windows لا يعرضه في سلة المحذوفات.",
    "The backup could not be written, so nothing was removed.": "تعذّرت كتابة النسخة الاحتياطية، فلم يُزل أي شيء.",
    "Left alone: Elauncher is not allowed to remove this.": "تُرك كما هو: لا يُسمح لبرنامج Elauncher بإزالته.", "Left alone: it is not in the current list.": "تُرك كما هو: ليس في القائمة الحالية.",
    "Left alone: this drive has no Recycle Bin, so it could not be brought back.": "تُرك كما هو: لا توجد سلة محذوفات لهذا القرص، فلا يمكن استعادته لاحقاً.",
    "Left alone: it is too large for the Recycle Bin, so it could not be brought back.": "تُرك كما هو: أكبر من سعة سلة المحذوفات، فلا يمكن استعادته لاحقاً.",
    "Left alone: it holds paths that are too long for the Recycle Bin, so it could not be brought back.": "تُرك كما هو: فيه مسارات أطول مما تقبله سلة المحذوفات، فلا يمكن استعادته لاحقاً.",
    "Left alone: Windows would have deleted it for good instead of moving it to the Recycle Bin.": "تُرك كما هو: كان Windows سيحذفه نهائياً بدلاً من نقله إلى سلة المحذوفات.",
    "Left alone: it holds more files now than when the list was shown.": "تُرك كما هو: فيه الآن ملفات أكثر مما كان عند عرض القائمة.",
    "This list is out of date. Open Clean Uninstall again.": "هذه القائمة قديمة. افتح الإزالة الشاملة من جديد.",
    "It starts with Windows again.": "سيعمل مع Windows من جديد.", "It no longer starts with Windows. You can switch it back on here.": "لن يعمل مع Windows بعد الآن. يمكنك تشغيله من جديد من هنا.",
    "Windows has no on/off switch for this entry.": "لا يوفّر Windows مفتاح تشغيل وإيقاف لهذا العنصر.",
    "The program may still be installed.": "ربما ما زال البرنامج مثبّتاً.", "No built-in uninstaller command registered for this app.": "لا يوجد أمر إزالة مسجّل لهذا البرنامج.",
    "The pack file changed after you looked at it, so it was not approved. Open it again to see what is in it now.": "تغيّر ملف الحزمة بعد أن اطلعت عليه، فلم يُعتمد. افتحه من جديد لترى محتواه الآن.",
    "Updates are only loaded over https.": "لا تُحمَّل التحديثات إلا عبر https.",
    folder: "مجلد", appdata: "بيانات التطبيق", startup: "بدء التشغيل", shortcut: "اختصار", registry: "السجل", task: "مهمة مجدولة", file: "ملف",
    // scan sources
    startmenu: "قائمة ابدأ", appx: "المتجر", games: "الألعاب", repos: "المستودعات", cli: "سطر الأوامر",
    // Windows services
    Running: "يعمل", Stopped: "متوقف", Manual: "يدوي", Automatic: "تلقائي", Disabled: "معطّل",
  };

  const PATTERNS = [
    [/^(.+) \(read-only\)$/, (m) => `${m[1]} (للقراءة فقط)`],
    [/^(npm|pnpm) \(global\)$/, (m) => `${m[1]} (عام)`],
    [/^Last non-Defender WU download event \(ID 44\): (.+)\.$/, (m) => `آخر تنزيل من تحديثات Windows عدا Defender (المعرّف 44): ${m[1] === "none" ? "لا يوجد" : m[1]}.`],
    [/^Last WU download event \(ID 44\): (.+)\.$/, (m) => `آخر تنزيل من تحديثات Windows (المعرّف 44): ${m[1]}.`],
    [/^Last automatic non-Defender download: none since lock \((.+)\)\.$/, (m) => `لم يحدث تنزيل تلقائي عدا Defender منذ القفل (${m[1]}).`],
    [/^Last automatic non-Defender download: (.+) \(after lock\)\.$/, (m) => `آخر تنزيل تلقائي عدا Defender: ${m[1]} (بعد القفل).`],
    [/^Elevated helper exited with code (-?\d+)\.$/, (m) => `انتهى المساعد بصلاحية المسؤول بالرمز ${m[1]}.`],
    [/^Startup shortcut \((.+)\)$/, (m) => `اختصار بدء التشغيل (${m[1]})`],
    [/^Startup registry \((.+)\)$/, (m) => `عنصر بدء التشغيل في السجل (${m[1]})`],
    [/^Shortcut \((.+)\)$/, (m) => `اختصار (${m[1]})`],
    [/^Scheduled Task \((.+)\)$/, (m) => `مهمة مجدولة (${m[1]})`],
    [/^Windows did not move it to the Recycle Bin \(code (.+)\)\.$/, (m) => `لم ينقله Windows إلى سلة المحذوفات (الرمز ${m[1]}).`],
    [/^Left alone: (.+) is in this folder\.$/, (m) => `تُرك كما هو: يوجد ${m[1]} في هذا المجلد.`],
    [/^Uninstaller exited with code (-?\d+)\..*$/, (m) => `انتهى المزيل بالرمز ${m[1]}. ربما ما زال البرنامج مثبّتاً.`],
    [/^Power plan: (.+)$/, (m) => `خطة الطاقة: ${loc(m[1])}`],
    [/^Layout: (.+)$/, (m) => `التخطيط: ${m[1]}`],
    [/^Snap (\d+) window\(s\)$/, (m) => `ترتيب ${arCount(+m[1], "window", true)}`],
    [/^(\d+) actions$/, (m) => arCount(+m[1], "action")],
    [/^(WiFi|Bluetooth) (on|off)\.$/, (m) => `${m[1] === "WiFi" ? "Wi-Fi" : m[1]}: ${m[2] === "on" ? "يعمل" : "متوقف"}.`],
    [/^(WiFi|Bluetooth) radio not found\.$/, (m) => `لم يُعثر على ${m[1] === "WiFi" ? "Wi-Fi" : m[1]} في هذا الجهاز.`],
    [/^Nothing to open for “(.+)”\.$/, (m) => `لا يوجد ما يُفتح باسم «${m[1]}».`],
    [/^Profile “(.+)” is on\.$/, (m) => `ملف التركيز «${loc(m[1])}» مفعّل.`],
    [/^Snapped “(.+)” \((\d+) placed(?:, (\d+) started)?\)(?: · not matched: (.+))?$/, (m) =>
      `تم ترتيب «${m[1]}» (${m[2]} في مكانها${m[3] ? `، ${m[3]} شُغّلت` : ""})${m[4] ? ` · لم تُطابق: ${m[4]}` : ""}`],
    [/^Imported profile from (.+)\.$/, (m) => `تم استيراد الملف الشخصي من ${m[1]}.`],
    [/^Profile import failed: (.+)$/s, (m) => `فشل استيراد الملف الشخصي: ${m[1]}`],
    [/^Import failed: (.+)$/s, (m) => `فشل الاستيراد: ${m[1]}`],
    [/^Couldn't read pack: (.+)$/s, (m) => `تعذّرت قراءة الحزمة: ${m[1]}`],
    [/^Couldn't save the note: (.+)$/s, (m) => `تعذّر حفظ الملاحظة: ${m[1]}`],
    [/^Downloading (.+)…$/, (m) => `جارٍ تنزيل ${m[1]}…`],
    [/^AI provider '(.+)' is not available\..*$/s, (m) => `مزود الذكاء «${m[1]}» غير متاح. فعّل حزمته أو اختر المحلي (Ollama) من الإعدادات.`],
    [/^Nothing is listening on :(\d+)\.$/, (m) => `لا توجد خدمة تعمل على المنفذ ${m[1]}.`],
    [/^(.+) is a protected process — not stopping it\.$/, (m) => `العملية ${m[1]} محمية ولن يتم إيقافها.`],
    [/^Stopped (.+) \(:(\d+)\)$/, (m) => `تم إيقاف ${m[1]} (المنفذ ${m[2]})`],
    [/^Couldn't stop (.+) \(exit (-?\d+)\)\.$/, (m) => `تعذّر إيقاف ${m[1]} (الرمز ${m[2]}).`],
    [/^listening on :(\d+)$/, (m) => `يعمل على المنفذ ${m[1]}`],
    [/^not listening on :(\d+)$/, (m) => `لا يستجيب على المنفذ ${m[1]}`],
    [/^reachable on the LAN · (\d+) ms$/, (m) => `متصل بالشبكة المحلية · ${m[1]} مللي ثانية`],
    [/^not answering on (.+)$/, (m) => `لا يستجيب على ${m[1]}`],
    [/^(\S+) running$/, (m) => `${m[1]} يعمل`],
  ];

  function isAr() {
    const s = EL.state && EL.state.cfg && EL.state.cfg.settings;
    return !!s && s.language === "ar";
  }

  // The Arabic for a known text, or the text itself: names the user typed pass through unchanged.
  function loc(text) {
    if (!isAr() || !text) return text;
    if (Object.prototype.hasOwnProperty.call(TEXT, text)) return TEXT[text];
    for (const [re, fn] of PATTERNS) { const m = re.exec(text); if (m) return fn(m); }
    return text;
  }

  Object.assign(EL, { loc, arCount });
})();
