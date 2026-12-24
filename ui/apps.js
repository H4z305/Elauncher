// The categories, in the order they are shown, with Arabic names and default colours. Names must match Categorizer.All.
const CATEGORIES = [
  { id: "Games", ar: "الألعاب", color: "pink" },
  { id: "Game tools", ar: "أدوات الألعاب", color: "lime" },
  { id: "Emulators", ar: "المحاكيات", color: "pink" },
  { id: "Browsers", ar: "المتصفحات", color: "cyan" },
  { id: "Communication", ar: "التواصل", color: "green" },
  { id: "Media", ar: "الوسائط", color: "rose" },
  { id: "Creative", ar: "التصميم والإبداع", color: "orange" },
  { id: "Office and notes", ar: "المكتب والملاحظات", color: "amber" },
  { id: "Development", ar: "التطوير", color: "cyan" },
  { id: "AI", ar: "الذكاء الاصطناعي", color: "violet" },
  { id: "Security and VPN", ar: "الأمان وVPN", color: "teal" },
  { id: "Files and cloud", ar: "الملفات والسحابة", color: "blue" },
  { id: "System and drivers", ar: "النظام والتعريفات", color: "green" },
  { id: "Utilities", ar: "أدوات مساعدة", color: "blue" },
  { id: "Command line tools", ar: "أدوات سطر الأوامر", color: "sand" },
  { id: "Other", ar: "أخرى", color: "sand" },
];

// A new catalog starts with what the host found on this PC (two folders). No program is ever assumed.
const SEED_VERSION = 4;

// Only for opening index.html in a plain browser while designing. The app never reads this list.
const PREVIEW_APPS = [
  { cat: "AI", name: "Ollama", note: "Ollama", pinned: true, port: 11434 },
  { cat: "AI", name: "ComfyUI", note: "Comfy Org", port: 8188, gpuHeavy: true },
  { cat: "Creative", name: "OBS Studio", note: "OBS Project" },
  { cat: "Creative", name: "GIMP", note: "The GIMP Team" },
  { cat: "Development", name: "Visual Studio Code", note: "Microsoft Corporation", pinned: true },
  { cat: "Development", name: "Notepad++", note: "Notepad++ Team" },
  { cat: "Files and cloud", name: "7-Zip File Manager", note: "Igor Pavlov" },
  { cat: "Office and notes", name: "Obsidian", note: "Obsidian", pinned: true },
  { cat: "Security and VPN", name: "Bitwarden", note: "Bitwarden Inc." },
  { cat: "Folders", name: "Downloads", kind: "folder", note: "downloads", pinned: true },
  { cat: "Folders", name: "Documents", kind: "folder", note: "documents" },
  { cat: "Workspaces", name: "AI stack", kind: "group", mode: "all", note: "Ollama + ComfyUI", items: [{ label: "Ollama", ref: "ollama" }, { label: "ComfyUI", ref: "comfyui" }] },
];
