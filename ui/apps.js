// Elauncher — minimal universal default catalog used on first run or "Reset catalog".
const SEED_VERSION = 3;

const GPU_HEAVY = ["ComfyUI", "Upscayl", "Video2X", "AI stack"];

const PORT_PATCH = { "ComfyUI": 8188, "Ollama": 11434 };

const DEFAULT_APPS = [
  // ---- Local AI ------------------------------------------------------------
  {cat:"Local AI", name:"Ollama", path:"%LOCALAPPDATA%\\Programs\\Ollama\\ollama app.exe", note:"local LLM runtime", pinned:true, port:11434},
  {cat:"Local AI", name:"LM Studio", path:"%LOCALAPPDATA%\\Programs\\LM Studio\\LM Studio.exe", note:"local LLM GUI"},
  {cat:"Local AI", name:"ComfyUI", path:"%USERPROFILE%\\tools\\start-comfyui.bat", note:"image generation · localhost:8188", port:8188},

  // ---- Content -------------------------------------------------------------
  {cat:"Content", name:"OBS Studio", path:"C:\\Program Files\\obs-studio\\bin\\64bit\\obs64.exe", note:"recording / streaming"},
  {cat:"Content", name:"Audacity", path:"C:\\Program Files\\Audacity\\audacity.exe", note:"audio editor"},
  {cat:"Content", name:"GIMP", path:"%LOCALAPPDATA%\\Programs\\GIMP 3\\bin\\gimp-3.exe", note:"image editor"},
  {cat:"Content", name:"Upscayl", path:"C:\\Program Files\\Upscayl\\Upscayl.exe", note:"AI image upscaler"},
  {cat:"Content", name:"ShareX", path:"C:\\Program Files\\ShareX\\ShareX.exe", note:"screenshot / capture", pinned:true},

  // ---- Dev -----------------------------------------------------------------
  {cat:"Dev", name:"VS Code", path:"%LOCALAPPDATA%\\Programs\\Microsoft VS Code\\Code.exe", note:"editor", pinned:true},
  {cat:"Dev", name:"Everything", path:"C:\\Program Files\\Everything\\Everything.exe", note:"instant file search"},
  {cat:"Dev", name:"PowerToys", path:"%LOCALAPPDATA%\\PowerToys\\PowerToys.exe", note:"utility suite"},
  {cat:"Dev", name:"Notepad++", path:"C:\\Program Files\\Notepad++\\notepad++.exe", note:"text editor"},
  {cat:"Dev", name:"7-Zip", path:"C:\\Program Files\\7-Zip\\7zFM.exe", note:"archive manager"},

  // ---- System --------------------------------------------------------------
  {cat:"System", name:"System Informer", path:"C:\\Program Files\\SystemInformer\\systeminformer.exe", note:"task manager+"},
  {cat:"System", name:"WizTree", path:"C:\\Program Files\\WizTree\\WizTree.exe", note:"disk space"},
  {cat:"System", name:"CrystalDiskInfo", path:"C:\\Program Files\\CrystalDiskInfo\\DiskInfo64.exe", note:"disk health"},

  // ---- Productivity --------------------------------------------------------
  {cat:"Productivity", name:"Obsidian", path:"%LOCALAPPDATA%\\Programs\\Obsidian\\Obsidian.exe", note:"notes & knowledge base", pinned:true},
  {cat:"Productivity", name:"Bitwarden", path:"%LOCALAPPDATA%\\Programs\\Bitwarden\\Bitwarden.exe", note:"password manager"},

  // ---- Folders + Workspaces ------------------------------------------------
  {cat:"Folders", name:"Downloads", kind:"folder", path:"%USERPROFILE%\\Downloads", note:"downloads", since:2, pinned:true},
  {cat:"Folders", name:"Documents", kind:"folder", path:"%USERPROFILE%\\Documents", note:"documents", since:2},

  {cat:"Workspaces", name:"AI stack", kind:"group", mode:"all", note:"Ollama + ComfyUI", since:2,
   items:[{label:"Ollama", ref:"ollama"}, {label:"ComfyUI", ref:"comfyui"}]},
];
