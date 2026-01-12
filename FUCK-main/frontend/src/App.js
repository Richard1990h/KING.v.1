import { useState, useEffect, useRef, useCallback } from "react";
import "@/App.css";
import axios from "axios";
import { Toaster, toast } from "sonner";
import { 
  Play, 
  Download, 
  FolderTree, 
  FileCode, 
  Terminal,
  Cpu,
  CheckCircle2,
  Loader2,
  ChevronRight,
  ChevronDown,
  File,
  Folder,
  Code2,
  Zap,
  Activity,
  AlertTriangle,
  PlayCircle,
  ExternalLink,
  Plus,
  RefreshCw,
  Wrench,
  XCircle,
  AlertOctagon,
  Bug,
  ShieldCheck,
  Save,
  Star,
  BookOpen,
  Trash2,
  Copy
} from "lucide-react";
import { Button } from "@/components/ui/button";
import { ScrollArea } from "@/components/ui/scroll-area";
import { Badge } from "@/components/ui/badge";
import {
  Tooltip,
  TooltipContent,
  TooltipProvider,
  TooltipTrigger,
} from "@/components/ui/tooltip";
import {
  Dialog,
  DialogContent,
  DialogHeader,
  DialogTitle,
  DialogDescription,
  DialogFooter,
} from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";

const BACKEND_URL = process.env.REACT_APP_BACKEND_URL || "http://localhost:8001";
const API = `${BACKEND_URL}/api`;
const WS_URL = BACKEND_URL ? BACKEND_URL.replace("https://", "wss://").replace("http://", "ws://") + "/api" : "ws://localhost:8001/api";

// Rating Stars Component
const RatingStars = ({ rating, onChange, size = "sm" }) => {
  const starSize = size === "sm" ? "w-4 h-4" : "w-5 h-5";
  return (
    <div className="flex gap-1">
      {[1, 2, 3, 4, 5, 6, 7, 8, 9, 10].map((star) => (
        <Star
          key={star}
          className={`${starSize} cursor-pointer transition-colors ${
            star <= rating ? "text-amber-400 fill-amber-400" : "text-zinc-600"
          }`}
          onClick={() => onChange && onChange(star)}
        />
      ))}
    </div>
  );
};

// Template Card Component
const TemplateCard = ({ template, onUse, onDelete }) => (
  <div className="p-3 border border-zinc-700 rounded-sm bg-zinc-900/50 hover:bg-zinc-800/50 transition-colors">
    <div className="flex items-start justify-between">
      <div className="flex-1 min-w-0">
        <h4 className="font-mono text-sm text-zinc-200 truncate">{template.name}</h4>
        <p className="font-mono text-[10px] text-zinc-500 mt-1 line-clamp-2">{template.description}</p>
      </div>
      <Badge variant="outline" className="text-[8px] ml-2 flex-shrink-0">
        {template.projectType}
      </Badge>
    </div>
    <div className="flex items-center justify-between mt-2">
      <div className="flex gap-0.5">
        {Array.from({ length: 10 }, (_, i) => (
          <Star
            key={i}
            className={`w-3 h-3 ${i < template.rating ? "text-amber-400 fill-amber-400" : "text-zinc-700"}`}
          />
        ))}
      </div>
      <div className="flex gap-1">
        <Tooltip>
          <TooltipTrigger asChild>
            <Button size="sm" variant="ghost" className="h-6 w-6 p-0" onClick={() => onUse(template)}>
              <Copy className="w-3 h-3 text-blue-400" />
            </Button>
          </TooltipTrigger>
          <TooltipContent>Use Template</TooltipContent>
        </Tooltip>
        <Tooltip>
          <TooltipTrigger asChild>
            <Button size="sm" variant="ghost" className="h-6 w-6 p-0" onClick={() => onDelete(template.id)}>
              <Trash2 className="w-3 h-3 text-red-400" />
            </Button>
          </TooltipTrigger>
          <TooltipContent>Delete</TooltipContent>
        </Tooltip>
      </div>
    </div>
  </div>
);

// Save Template Dialog
const SaveTemplateDialog = ({ open, onClose, onSave, projectPrompt }) => {
  const [name, setName] = useState("");
  const [description, setDescription] = useState("");
  const [rating, setRating] = useState(5);
  const [tags, setTags] = useState("");

  useEffect(() => {
    if (open && projectPrompt) {
      setDescription(projectPrompt);
    }
  }, [open, projectPrompt]);

  const handleSave = () => {
    if (!name.trim()) {
      toast.error("Please enter a template name");
      return;
    }
    onSave({
      name: name.trim(),
      description: description.trim(),
      rating,
      tags: tags.split(",").map(t => t.trim()).filter(Boolean)
    });
    setName("");
    setDescription("");
    setRating(5);
    setTags("");
  };

  return (
    <Dialog open={open} onOpenChange={onClose}>
      <DialogContent className="bg-zinc-900 border-zinc-700 max-w-md">
        <DialogHeader>
          <DialogTitle className="flex items-center gap-2 font-mono text-emerald-400">
            <Save className="w-5 h-5" />
            Save as Template
          </DialogTitle>
          <DialogDescription className="font-mono text-xs text-zinc-400">
            Save this project as a reusable template with a rating
          </DialogDescription>
        </DialogHeader>
        <div className="space-y-4 py-4">
          <div>
            <label className="font-mono text-xs text-zinc-400">Template Name</label>
            <Input
              value={name}
              onChange={(e) => setName(e.target.value)}
              placeholder="e.g., Calculator App"
              className="mt-1 bg-zinc-800 border-zinc-700 font-mono text-sm"
            />
          </div>
          <div>
            <label className="font-mono text-xs text-zinc-400">Description</label>
            <textarea
              value={description}
              onChange={(e) => setDescription(e.target.value)}
              placeholder="What does this template do?"
              className="mt-1 w-full h-20 bg-zinc-800 border border-zinc-700 rounded-sm p-2 font-mono text-sm text-zinc-200 resize-none"
            />
          </div>
          <div>
            <label className="font-mono text-xs text-zinc-400 block mb-2">Rating (1-10, 10 = Perfect)</label>
            <div className="flex items-center gap-3">
              <RatingStars rating={rating} onChange={setRating} />
              <span className="font-mono text-lg text-amber-400">{rating}/10</span>
            </div>
          </div>
          <div>
            <label className="font-mono text-xs text-zinc-400">Tags (comma-separated)</label>
            <Input
              value={tags}
              onChange={(e) => setTags(e.target.value)}
              placeholder="python, calculator, beginner"
              className="mt-1 bg-zinc-800 border-zinc-700 font-mono text-sm"
            />
          </div>
        </div>
        <DialogFooter>
          <Button variant="outline" onClick={onClose} className="font-mono">
            Cancel
          </Button>
          <Button onClick={handleSave} className="bg-emerald-600 hover:bg-emerald-500 font-mono">
            <Save className="w-4 h-4 mr-2" />
            Save Template
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
};

// Agent status component
const AgentStatus = ({ agent, status, message }) => {
  const agentConfig = {
    planner: { color: "text-purple-400", bg: "bg-purple-500/20", icon: Cpu },
    developer: { color: "text-blue-400", bg: "bg-blue-500/20", icon: Code2 },
    tester: { color: "text-orange-400", bg: "bg-orange-500/20", icon: ShieldCheck },
  };

  const config = agentConfig[agent] || agentConfig.planner;
  const Icon = config.icon;
  const isActive = status === "active";

  return (
    <div 
      data-testid={`agent-status-${agent}`}
      className={`flex items-center gap-2 p-2 rounded-sm border ${
        isActive ? `border-${agent === 'planner' ? 'purple' : agent === 'developer' ? 'blue' : 'orange'}-500/50 ${config.bg}` : 'border-zinc-800'
      }`}
    >
      <div className={`agent-dot ${isActive ? 'active' : ''} ${isActive ? config.color.replace('text-', 'bg-') : 'bg-zinc-600'}`} />
      <Icon className={`w-4 h-4 ${isActive ? config.color : 'text-zinc-500'}`} />
      <span className={`font-mono text-xs uppercase tracking-wider ${isActive ? config.color : 'text-zinc-500'}`}>
        {agent}
      </span>
      {isActive && (
        <Loader2 className={`w-3 h-3 animate-spin ${config.color} ml-auto`} />
      )}
    </div>
  );
};

// File tree component
const FileTreeItem = ({ name, path, type, children, level = 0, selectedFile, onSelect }) => {
  const [expanded, setExpanded] = useState(true);
  const isFolder = type === "folder";
  const isSelected = selectedFile === path;

  const getFileIcon = (filename) => {
    const ext = filename.split(".").pop()?.toLowerCase();
    const iconMap = {
      cs: "text-green-400",
      csproj: "text-purple-400",
      sln: "text-blue-400",
      js: "text-yellow-400",
      jsx: "text-yellow-400",
      ts: "text-blue-400",
      tsx: "text-blue-400",
      json: "text-orange-400",
      md: "text-zinc-400",
      html: "text-red-400",
      css: "text-cyan-400",
    };
    return iconMap[ext] || "text-zinc-400";
  };

  return (
    <div data-testid={`file-tree-item-${path}`}>
      <div
        className={`file-tree-item flex items-center gap-1 py-1 px-2 cursor-pointer ${
          isSelected ? "selected bg-zinc-800" : ""
        }`}
        style={{ paddingLeft: `${level * 12 + 8}px` }}
        onClick={() => {
          if (isFolder) {
            setExpanded(!expanded);
          } else {
            onSelect(path);
          }
        }}
      >
        {isFolder ? (
          <>
            {expanded ? (
              <ChevronDown className="w-3 h-3 text-zinc-500" />
            ) : (
              <ChevronRight className="w-3 h-3 text-zinc-500" />
            )}
            <Folder className="w-4 h-4 text-zinc-400" />
          </>
        ) : (
          <>
            <span className="w-3" />
            <File className={`w-4 h-4 ${getFileIcon(name)}`} />
          </>
        )}
        <span className="font-mono text-xs text-zinc-300 truncate">{name}</span>
      </div>
      {isFolder && expanded && children && (
        <div>
          {children.map((child, idx) => (
            <FileTreeItem
              key={`${child.path}-${idx}`}
              {...child}
              level={level + 1}
              selectedFile={selectedFile}
              onSelect={onSelect}
            />
          ))}
        </div>
      )}
    </div>
  );
};

// Build file tree from flat file list
const buildFileTree = (files) => {
  const root = { name: "root", type: "folder", path: "", children: [] };
  const paths = Object.keys(files).sort();

  paths.forEach((filePath) => {
    const parts = filePath.split("/");
    let current = root;

    parts.forEach((part, idx) => {
      const isFile = idx === parts.length - 1;
      const currentPath = parts.slice(0, idx + 1).join("/");
      
      let existing = current.children?.find((c) => c.name === part);
      
      if (!existing) {
        existing = {
          name: part,
          path: currentPath,
          type: isFile ? "file" : "folder",
          children: isFile ? undefined : [],
        };
        current.children = current.children || [];
        current.children.push(existing);
      }
      
      if (!isFile) {
        current = existing;
      }
    });
  });

  return root.children;
};

// Log entry component
const LogEntry = ({ message }) => {
  const getLogColor = (msg) => {
    if (msg.includes("❌") || msg.includes("failed") || msg.includes("error") || msg.includes("Failed")) {
      return "text-red-400";
    }
    if (msg.includes("✅") || msg.includes("completed") || msg.includes("success") || msg.includes("Successfully") || msg.includes("works")) {
      return "text-emerald-400";
    }
    if (msg.includes("⚠️") || msg.includes("warning") || msg.includes("Warning")) {
      return "text-amber-400";
    }
    if (msg.includes("🎯") || msg.includes("Planning") || msg.includes("Planner")) {
      return "text-purple-400";
    }
    if (msg.includes("✍️") || msg.includes("🔧") || msg.includes("Developer") || msg.includes("Writing") || msg.includes("fixing") || msg.includes("Fixing")) {
      return "text-blue-400";
    }
    if (msg.includes("🔍") || msg.includes("🔨") || msg.includes("Validat") || msg.includes("Tester") || msg.includes("Build")) {
      return "text-orange-400";
    }
    if (msg.includes("🔄") || msg.includes("Fallback") || msg.includes("Recovery")) {
      return "text-cyan-400";
    }
    return "text-zinc-400";
  };

  return (
    <div className={`log-entry font-mono text-xs ${getLogColor(message)} py-0.5`}>
      {message}
    </div>
  );
};

// Execution Output Dialog
const ExecutionDialog = ({ open, onClose, result }) => {
  if (!result) return null;

  return (
    <Dialog open={open} onOpenChange={onClose}>
      <DialogContent className="max-w-3xl max-h-[80vh] bg-zinc-900 border-zinc-700">
        <DialogHeader>
          <DialogTitle className="flex items-center gap-2 font-mono text-white">
            <Terminal className="w-5 h-5" />
            Execution Output
            <Badge 
              variant={result.success ? "default" : "destructive"}
              className="ml-2"
            >
              {result.success ? "SUCCESS" : "FAILED"}
            </Badge>
            <Badge variant="outline" className="ml-1">
              {result.execution_type}
            </Badge>
            {result.build_passed !== undefined && (
              <Badge 
                variant={result.build_passed ? "default" : "destructive"}
                className="ml-1"
              >
                {result.build_passed ? "BUILD OK" : "BUILD FAILED"}
              </Badge>
            )}
          </DialogTitle>
        </DialogHeader>
        <div className="space-y-4">
          {result.output && (
            <div>
              <p className="font-mono text-[10px] text-zinc-500 uppercase tracking-widest mb-1">Output</p>
              <ScrollArea className="h-64 bg-black rounded-sm p-3">
                <pre className="font-mono text-xs text-emerald-400 whitespace-pre-wrap">
                  {result.output}
                </pre>
              </ScrollArea>
            </div>
          )}
          {result.error && (
            <div>
              <p className="font-mono text-[10px] text-zinc-500 uppercase tracking-widest mb-1">
                {result.success ? "Info" : "Error"}
              </p>
              <ScrollArea className="h-32 bg-black rounded-sm p-3">
                <pre className={`font-mono text-xs whitespace-pre-wrap ${result.success ? 'text-yellow-400' : 'text-red-400'}`}>
                  {result.error}
                </pre>
              </ScrollArea>
            </div>
          )}
          {result.compiler_errors && result.compiler_errors.length > 0 && (
            <div>
              <p className="font-mono text-[10px] text-zinc-500 uppercase tracking-widest mb-1">
                Compiler Errors ({result.compiler_errors.length})
              </p>
              <ScrollArea className="h-32 bg-black rounded-sm p-3">
                {result.compiler_errors.slice(0, 10).map((err, idx) => (
                  <div key={idx} className="font-mono text-xs text-red-400 py-0.5">
                    <span className="text-zinc-500">[{err.category}]</span> {err.code}: {err.message}
                    {err.file && <span className="text-zinc-600 ml-2">({err.file}:{err.line})</span>}
                  </div>
                ))}
                {result.compiler_errors.length > 10 && (
                  <div className="font-mono text-xs text-zinc-500 mt-2">
                    ... and {result.compiler_errors.length - 10} more errors
                  </div>
                )}
              </ScrollArea>
            </div>
          )}
          {result.execution_type === "desktop" && (
            <div className="p-3 bg-amber-500/10 border border-amber-500/30 rounded-sm">
              <p className="font-mono text-xs text-amber-400">
                <AlertTriangle className="w-4 h-4 inline mr-2" />
                This is a Windows desktop application. Download the ZIP and run on Windows with .NET installed.
              </p>
            </div>
          )}
        </div>
      </DialogContent>
    </Dialog>
  );
};

// Project Choice Dialog
const ProjectChoiceDialog = ({ open, onClose, onNewProject, onExtendProject }) => {
  return (
    <Dialog open={open} onOpenChange={onClose}>
      <DialogContent className="max-w-md bg-zinc-900 border-zinc-700">
        <DialogHeader>
          <DialogTitle className="flex items-center gap-2 font-mono text-white">
            <RefreshCw className="w-5 h-5 text-emerald-400" />
            Project Options
          </DialogTitle>
          <DialogDescription className="text-zinc-400 font-mono text-sm">
            You have an existing project. Would you like to start fresh or add to it?
          </DialogDescription>
        </DialogHeader>
        <DialogFooter className="flex gap-3 sm:gap-3">
          <Button
            data-testid="new-project-btn"
            onClick={onNewProject}
            variant="outline"
            className="flex-1 border-zinc-700 text-zinc-300 hover:bg-zinc-800 font-mono"
          >
            <Plus className="w-4 h-4 mr-2" />
            New Project
          </Button>
          <Button
            data-testid="extend-project-btn"
            onClick={onExtendProject}
            className="flex-1 bg-emerald-600 hover:bg-emerald-500 text-white font-mono"
          >
            <Wrench className="w-4 h-4 mr-2" />
            Add to Existing
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
};

// Build Warning Dialog for Export
const BuildWarningDialog = ({ open, onClose, onDownload, warningData }) => {
  if (!warningData) return null;

  return (
    <Dialog open={open} onOpenChange={onClose}>
      <DialogContent className="max-w-lg bg-zinc-900 border-zinc-700">
        <DialogHeader>
          <DialogTitle className="flex items-center gap-2 font-mono text-amber-400">
            <AlertOctagon className="w-5 h-5" />
            Build Warning
          </DialogTitle>
          <DialogDescription className="text-zinc-400 font-mono text-sm">
            {warningData.message}
          </DialogDescription>
        </DialogHeader>
        
        <div className="space-y-3">
          <div className="p-3 bg-red-500/10 border border-red-500/30 rounded-sm">
            <p className="font-mono text-xs text-red-400 mb-2">
              <Bug className="w-4 h-4 inline mr-2" />
              {warningData.errorCount} compiler error(s) detected
            </p>
            {warningData.diagnosticsPreview && (
              <ScrollArea className="h-24 bg-black/50 rounded p-2 mt-2">
                {warningData.diagnosticsPreview.map((err, idx) => (
                  <div key={idx} className="font-mono text-[10px] text-red-300 py-0.5">
                    {err}
                  </div>
                ))}
              </ScrollArea>
            )}
          </div>

          <div className="p-3 bg-amber-500/10 border border-amber-500/30 rounded-sm">
            <p className="font-mono text-xs text-amber-400">
              <AlertTriangle className="w-4 h-4 inline mr-2" />
              The ZIP will include a <code className="bg-zinc-800 px-1 rounded">_codegen_diagnostics</code> folder with error reports to help you debug.
            </p>
          </div>
        </div>

        <DialogFooter className="flex gap-3 sm:gap-3">
          <Button
            onClick={onClose}
            variant="outline"
            className="flex-1 border-zinc-700 text-zinc-300 hover:bg-zinc-800 font-mono"
          >
            <XCircle className="w-4 h-4 mr-2" />
            Cancel
          </Button>
          <Button
            onClick={onDownload}
            className="flex-1 bg-amber-600 hover:bg-amber-500 text-white font-mono"
          >
            <Download className="w-4 h-4 mr-2" />
            Download Anyway
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
};

function App() {
  const [prompt, setPrompt] = useState("");
  const [currentJob, setCurrentJob] = useState(null);
  const [logs, setLogs] = useState([]);
  const [files, setFiles] = useState({});
  const [selectedFile, setSelectedFile] = useState(null);
  const [fileContent, setFileContent] = useState("");
  const [isRunning, setIsRunning] = useState(false);
  const [isExecuting, setIsExecuting] = useState(false);
  const [executionResult, setExecutionResult] = useState(null);
  const [showExecutionDialog, setShowExecutionDialog] = useState(false);
  const [showProjectChoiceDialog, setShowProjectChoiceDialog] = useState(false);
  const [showBuildWarningDialog, setShowBuildWarningDialog] = useState(false);
  const [buildWarningData, setBuildWarningData] = useState(null);
  const [agentStatus, setAgentStatus] = useState({
    planner: { status: "idle", message: "" },
    developer: { status: "idle", message: "" },
    tester: { status: "idle", message: "" },
  });
  const [healthStatus, setHealthStatus] = useState(null);
  const [isAutoFixing, setIsAutoFixing] = useState(false);
  const [buildPassed, setBuildPassed] = useState(null);
  
  // Template states
  const [templates, setTemplates] = useState([]);
  const [showTemplates, setShowTemplates] = useState(false);
  const [showSaveTemplateDialog, setShowSaveTemplateDialog] = useState(false);
  
  const wsRef = useRef(null);
  const logsEndRef = useRef(null);

  // Load templates
  const loadTemplates = useCallback(async () => {
    try {
      const response = await axios.get(`${API}/templates`);
      setTemplates(response.data.templates || []);
    } catch (e) {
      console.error("Failed to load templates:", e);
    }
  }, []);

  // Check health on mount
  useEffect(() => {
    const checkHealth = async () => {
      try {
        const response = await axios.get(`${API}/health`);
        setHealthStatus(response.data);
      } catch (e) {
        console.error("Health check failed:", e);
        setHealthStatus({ status: "error", ollama_available: false, fallback_available: false });
      }
    };
    checkHealth();
    loadTemplates();
  }, [loadTemplates]);

  // Save as template
  const handleSaveTemplate = async (templateData) => {
    if (!currentJob?.id) {
      toast.error("No project to save");
      return;
    }
    
    try {
      const response = await axios.post(`${API}/jobs/${currentJob.id}/save-template`, templateData);
      toast.success(`Template "${response.data.name}" saved with rating ${response.data.rating}/10!`);
      setShowSaveTemplateDialog(false);
      loadTemplates();
    } catch (e) {
      console.error("Failed to save template:", e);
      toast.error("Failed to save template: " + (e.response?.data?.detail || e.message));
    }
  };

  // Use template
  const handleUseTemplate = async (template) => {
    try {
      const response = await axios.post(`${API}/templates/${template.id}/create-job`);
      setCurrentJob(response.data);
      setPrompt(template.prompt);
      
      // Load the template files
      const templateDetail = await axios.get(`${API}/templates/${template.id}`);
      setFiles(templateDetail.data.files || {});
      setBuildPassed(true);
      
      toast.success(`Loaded template "${template.name}"`);
      setShowTemplates(false);
    } catch (e) {
      console.error("Failed to use template:", e);
      toast.error("Failed to use template");
    }
  };

  // Delete template
  const handleDeleteTemplate = async (templateId) => {
    try {
      await axios.delete(`${API}/templates/${templateId}`);
      toast.success("Template deleted");
      loadTemplates();
    } catch (e) {
      toast.error("Failed to delete template");
    }
  };

  // Auto-scroll logs
  useEffect(() => {
    logsEndRef.current?.scrollIntoView({ behavior: "smooth" });
  }, [logs]);

  // WebSocket connection
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const connectWebSocket = useCallback((jobId) => {
    if (wsRef.current) {
      wsRef.current.close();
    }

    const ws = new WebSocket(`${WS_URL}/ws/${jobId}`);
    
    ws.onopen = () => {
      console.log("WebSocket connected");
    };

    ws.onmessage = (event) => {
      const data = JSON.parse(event.data);
      console.log("WS message:", data);

      switch (data.type) {
        case "state":
        case "job_state":
          setCurrentJob(data.job || data);
          setLogs(data.job?.logs || data.logs || []);
          setFiles(data.job?.files || data.files || {});
          setBuildPassed(data.job?.buildPassed || data.buildPassed);
          break;
        
        case "job_update":
          setCurrentJob((prev) => prev ? { ...prev, ...data } : null);
          break;
        
        case "status":
          // Update agent status based on backend status message
          if (data.agent) {
            const agentName = data.agent;
            setAgentStatus((prev) => ({
              ...prev,
              [agentName]: { status: data.status === "active" ? "active" : "idle", message: "" },
            }));
          }
          // Update current job status
          if (data.status) {
            setCurrentJob((prev) => prev ? { ...prev, status: data.status } : null);
          }
          break;
        
        case "log":
          setLogs((prev) => [...prev, data.message]);
          break;
        
        case "agent_status":
          setAgentStatus((prev) => ({
            ...prev,
            [data.agent]: { status: data.status, message: data.message },
          }));
          if (data.status === "completed" || data.status === "error") {
            setTimeout(() => {
              setAgentStatus((prev) => ({
                ...prev,
                [data.agent]: { status: "idle", message: "" },
              }));
            }, 2000);
          }
          // Check if auto-fixing
          if (data.agent === "developer" && data.message?.includes("Fixing")) {
            setIsAutoFixing(true);
          } else if (data.agent === "tester" && data.status === "completed") {
            setIsAutoFixing(false);
          }
          break;
        
        case "file":
          // Backend sends file creation/update events - we track the path
          // Actual content will be fetched when job completes
          break;
        
        case "file_created":
        case "file_updated":
          setFiles((prev) => ({ ...prev, [data.file_path]: data.content }));
          break;
        
        case "complete":
          // Job completed - fetch all files from API
          setIsRunning(false);
          setIsAutoFixing(false);
          setBuildPassed(data.buildPassed !== false);
          
          // Update job status
          setCurrentJob((prev) => prev ? { 
            ...prev, 
            status: "completed",
            buildPassed: data.buildPassed !== false
          } : null);
          
          // Reset all agent statuses
          setAgentStatus({
            planner: { status: "idle", message: "" },
            developer: { status: "idle", message: "" },
            tester: { status: "idle", message: "" },
          });
          
          // Fetch files from API using the jobId from the WebSocket connection
          axios.get(`${API}/jobs/${jobId}/files`)
            .then(response => {
              setFiles(response.data.files || {});
              const fileCount = Object.keys(response.data.files || {}).length;
              if (data.buildPassed !== false) {
                toast.success(`✅ Project generated with ${fileCount} files!`);
              } else {
                toast.warning(`⚠️ Project generated with ${fileCount} files. Some issues detected.`);
              }
            })
            .catch(err => {
              console.error("Failed to fetch files:", err);
            });
          break;
        
        case "execution_success":
          toast.success("Code executed successfully!");
          setExecutionResult({ success: true, output: data.output, execution_type: data.execution_type || "console" });
          setShowExecutionDialog(true);
          break;
        
        case "execution_failed":
          toast.warning("Execution failed - Developer is fixing...");
          setIsAutoFixing(true);
          break;
        
        case "error":
          setIsRunning(false);
          setIsAutoFixing(false);
          setCurrentJob((prev) => prev ? { ...prev, status: "failed" } : null);
          setAgentStatus({
            planner: { status: "idle", message: "" },
            developer: { status: "idle", message: "" },
            tester: { status: "idle", message: "" },
          });
          toast.error(`Error: ${data.message}`);
          break;
        
        case "job_completed":
          setIsRunning(false);
          setIsAutoFixing(false);
          setBuildPassed(data.buildPassed);
          
          // Update job status
          setCurrentJob((prev) => prev ? { 
            ...prev, 
            status: data.status,
            buildPassed: data.buildPassed 
          } : null);
          
          // Reset all agent statuses immediately
          setAgentStatus({
            planner: { status: "idle", message: "" },
            developer: { status: "idle", message: "" },
            tester: { status: "idle", message: "" },
          });
          
          if (data.status === "completed" && data.buildPassed) {
            toast.success(`✅ Project generated with ${data.fileCount} files! Build successful.`);
          } else if (data.status === "completed_with_warnings" || !data.buildPassed) {
            toast.warning(`⚠️ Project generated with ${data.fileCount} files. Build has ${data.errorCount || 'some'} errors.`);
          } else {
            toast.success(`Project generated with ${data.fileCount} files!`);
          }
          break;
        
        case "job_failed":
          setIsRunning(false);
          setIsAutoFixing(false);
          setBuildPassed(false);
          
          // Update job status
          setCurrentJob((prev) => prev ? { 
            ...prev, 
            status: "failed"
          } : null);
          
          // Reset all agent statuses immediately
          setAgentStatus({
            planner: { status: "idle", message: "" },
            developer: { status: "idle", message: "" },
            tester: { status: "idle", message: "" },
          });
          
          toast.error(`Job failed: ${data.error}`);
          break;
        
        default:
          break;
      }
    };

    ws.onerror = (error) => {
      console.error("WebSocket error:", error);
    };

    ws.onclose = () => {
      console.log("WebSocket closed");
    };

    wsRef.current = ws;

    return () => {
      ws.close();
    };
  }, []);

  // Handle Run button click
  const handleRunClick = () => {
    if (!prompt.trim()) {
      toast.error("Please enter a project description");
      return;
    }

    // Check if there's an existing project with files
    if (currentJob && Object.keys(files).length > 0) {
      setShowProjectChoiceDialog(true);
    } else {
      startNewProject();
    }
  };

  // Start new project
  const startNewProject = async () => {
    setShowProjectChoiceDialog(false);
    setIsRunning(true);
    setLogs([]);
    setFiles({});
    setSelectedFile(null);
    setFileContent("");
    setExecutionResult(null);
    setBuildPassed(null);
    setAgentStatus({
      planner: { status: "idle", message: "" },
      developer: { status: "idle", message: "" },
      tester: { status: "idle", message: "" },
    });

    try {
      const response = await axios.post(`${API}/jobs`, { prompt });
      const job = response.data;
      setCurrentJob(job);
      connectWebSocket(job.id);
      toast.info("Job started! Planning project...");
    } catch (e) {
      console.error("Failed to create job:", e);
      toast.error("Failed to start job: " + (e.response?.data?.detail || e.message));
      setIsRunning(false);
    }
  };

  // Extend existing project
  const extendProject = async () => {
    setShowProjectChoiceDialog(false);
    if (!currentJob) return;
    
    setIsRunning(true);
    setExecutionResult(null);
    setBuildPassed(null);
    setAgentStatus({
      planner: { status: "idle", message: "" },
      developer: { status: "idle", message: "" },
      tester: { status: "idle", message: "" },
    });

    try {
      const response = await axios.post(`${API}/jobs/${currentJob.id}/extend`, { prompt });
      const job = response.data;
      setCurrentJob(job);
      setLogs([]);
      connectWebSocket(job.id);
      toast.info("Extending project with new features...");
    } catch (e) {
      console.error("Failed to extend project:", e);
      toast.error("Failed to extend project: " + (e.response?.data?.detail || e.message));
      setIsRunning(false);
    }
  };

  // Execute code
  const handleExecute = async () => {
    if (!currentJob?.id) return;
    
    setIsExecuting(true);
    try {
      const response = await axios.post(`${API}/jobs/${currentJob.id}/execute`);
      setExecutionResult(response.data);
      setShowExecutionDialog(true);
      setBuildPassed(response.data.build_passed);
      
      if (response.data.success) {
        toast.success("Code executed successfully!");

        // If this is a web project, open live preview in a new window
        if (response.data.execution_type === "web") {
          const previewUrl = `${API}/jobs/${currentJob.id}/web-preview`;
          window.open(previewUrl, "_blank", "noopener,noreferrer");
        }
      } else {
        toast.error("Execution failed - see output for details");
      }
    } catch (e) {
      console.error("Execution failed:", e);
      toast.error("Execution request failed: " + (e.response?.data?.detail || e.message));
    } finally {
      setIsExecuting(false);
    }
  };

  // Debug mode: re-run build/execution for current job
  const handleDebug = async () => {
    if (!currentJob?.id) return;

    setIsExecuting(true);
    try {
      const response = await axios.post(`${API}/jobs/${currentJob.id}/retry-build`);
      const debugResult = {
        success: response.data.success,
        output: response.data.output,
        error: response.data.error,
        execution_type: "debug",
        build_passed: response.data.buildPassed,
        compiler_errors: [],
      };
      setExecutionResult(debugResult);
      setShowExecutionDialog(true);
      setBuildPassed(response.data.buildPassed);

      if (response.data.buildPassed && response.data.success) {
        toast.success("Debug run passed - build and execution successful.");
      } else if (response.data.buildPassed) {
        toast.warning("Debug run: build passed, but execution reported issues.");
      } else {
        toast.error("Debug run: build failed - see output for details.");
      }
    } catch (e) {
      console.error("Debug run failed:", e);
      toast.error("Debug run failed: " + (e.response?.data?.detail || e.message));
    } finally {
      setIsExecuting(false);
    }
  };

  // Load file content
  const handleFileSelect = async (path) => {
    setSelectedFile(path);
    
    // First try local state
    if (files[path]) {
      setFileContent(files[path]);
      return;
    }
    
    // Otherwise fetch from API
    if (currentJob?.id) {
      try {
        // Encode each path segment separately to handle slashes properly
        const safePath = path.split("/").map(segment => encodeURIComponent(segment)).join("/");
        const response = await axios.get(`${API}/jobs/${currentJob.id}/file/${safePath}`);
        setFileContent(response.data.content);
      } catch (e) {
        console.error("Failed to load file:", e);
        setFileContent("// Failed to load file content\n// Error: " + (e.response?.data?.detail || e.message));
      }
    }
  };

  // Export ZIP with build gate
  const handleExport = async () => {
    if (!currentJob?.id) return;
    
    try {
      // First check if build passed
      const response = await axios.get(`${API}/jobs/${currentJob.id}/export`);
      
      // Check if we got a warning response (JSON) instead of a blob
      if (response.data && response.data.warning) {
        // Show warning dialog
        setBuildWarningData(response.data);
        setShowBuildWarningDialog(true);
        return;
      }
      
      // Direct download
      downloadBlob(response.data);
    } catch (e) {
      // Check if error response has warning data
      if (e.response?.data?.warning) {
        setBuildWarningData(e.response.data);
        setShowBuildWarningDialog(true);
        return;
      }
      console.error("Failed to export:", e);
      toast.error("Failed to export project");
    }
  };

  // Download with acknowledgment
  const handleDownloadWithAcknowledgment = async () => {
    setShowBuildWarningDialog(false);
    
    try {
      const response = await axios.get(`${API}/jobs/${currentJob.id}/export?acknowledgeBuildFailure=true`, {
        responseType: "blob",
      });
      downloadBlob(response.data);
      toast.warning("Downloaded incomplete project with diagnostics");
    } catch (e) {
      console.error("Failed to export:", e);
      toast.error("Failed to export project");
    }
  };

  const downloadBlob = (data) => {
    const url = window.URL.createObjectURL(new Blob([data]));
    const link = document.createElement("a");
    link.href = url;
    const jobIdShort = currentJob?.id?.slice(0, 8) || "unknown";
    const filename = buildPassed === false 
      ? `project-${jobIdShort}-INCOMPLETE.zip`
      : `project-${jobIdShort}.zip`;
    link.setAttribute("download", filename);
    document.body.appendChild(link);
    link.click();
    link.remove();
    window.URL.revokeObjectURL(url);
    toast.success("Project exported successfully!");
  };

  const fileTree = buildFileTree(files);
  const fileCount = Object.keys(files).length;
  const canExecute = (currentJob?.status === "completed" || currentJob?.status === "completedwithwarnings") && fileCount > 0 && !isAutoFixing;

  return (
    <TooltipProvider>
      <div className="h-screen w-screen overflow-hidden bg-[#09090b] text-white">
        {/* Scanlines overlay */}
        <div className="scanlines" />
        
        {/* Main grid layout */}
        <div className="grid grid-cols-12 h-full relative z-10">
          {/* Left Sidebar - Agents & Status */}
          <div className="col-span-2 border-r border-zinc-800 bg-zinc-950/50 flex flex-col">
            {/* Logo/Header */}
            <div className="p-3 border-b border-zinc-800">
              <div className="flex items-center gap-2">
                <Zap className="w-5 h-5 text-emerald-400" />
                <span className="font-mono font-bold text-sm tracking-tight">CODEGEN</span>
                <Badge variant="outline" className="text-[8px] px-1 py-0">v3</Badge>
              </div>
              <p className="font-mono text-[10px] text-zinc-500 mt-1 uppercase tracking-widest">
                Compiler-Driven AI
              </p>
            </div>

            {/* Health Status */}
            <div className="p-3 border-b border-zinc-800">
              <p className="font-mono text-[10px] text-zinc-500 uppercase tracking-widest mb-2">
                LLM Status
              </p>
              <div className="space-y-1">
                <div className="flex items-center gap-2">
                  <div className={`agent-dot ${healthStatus?.ollamaAvailable ? 'bg-emerald-500' : 'bg-zinc-600'}`} />
                  <span className="font-mono text-xs text-zinc-400">Ollama</span>
                  <span className={`font-mono text-[10px] ml-auto ${healthStatus?.ollamaAvailable ? 'text-emerald-400' : 'text-zinc-500'}`}>
                    {healthStatus?.ollamaAvailable ? 'ONLINE' : 'OFFLINE'}
                  </span>
                </div>
                {healthStatus?.ollamaAvailable && healthStatus?.ollamaModel && (
                  <div className="flex items-center gap-2 pl-4">
                    <span className="font-mono text-[10px] text-zinc-500">Model:</span>
                    <span className="font-mono text-[10px] text-emerald-400 truncate">
                      {healthStatus.ollamaModel}
                    </span>
                  </div>
                )}
                {healthStatus?.availableModels?.length > 1 && (
                  <Tooltip>
                    <TooltipTrigger asChild>
                      <div className="flex items-center gap-2 pl-4 cursor-help">
                        <span className="font-mono text-[10px] text-zinc-500">
                          +{healthStatus.availableModels.length - 1} more
                        </span>
                      </div>
                    </TooltipTrigger>
                    <TooltipContent side="right" className="bg-zinc-800 border-zinc-700">
                      <p className="font-mono text-xs text-zinc-300">
                        {healthStatus.availableModels.join(', ')}
                      </p>
                    </TooltipContent>
                  </Tooltip>
                )}
                <div className="flex items-center gap-2">
                  <div className={`agent-dot ${healthStatus?.fallbackAvailable ? 'bg-blue-500' : 'bg-zinc-600'}`} />
                  <span className="font-mono text-xs text-zinc-400">API Fallback</span>
                  <span className={`font-mono text-[10px] ml-auto ${healthStatus?.fallbackAvailable ? 'text-blue-400' : 'text-zinc-500'}`}>
                    {healthStatus?.fallbackAvailable ? 'READY' : 'N/A'}
                  </span>
                </div>
              </div>
            </div>

            {/* Agent Status */}
            <div className="p-3 flex-1">
              <p className="font-mono text-[10px] text-zinc-500 uppercase tracking-widest mb-2">
                Agents
              </p>
              <div className="space-y-2">
                <AgentStatus agent="planner" {...agentStatus.planner} />
                <AgentStatus agent="developer" {...agentStatus.developer} />
                <AgentStatus agent="tester" {...agentStatus.tester} />
              </div>
              
              {isAutoFixing && (
                <div className="mt-3 p-2 bg-blue-500/10 border border-blue-500/30 rounded-sm">
                  <div className="flex items-center gap-2">
                    <Wrench className="w-4 h-4 text-blue-400 animate-pulse" />
                    <span className="font-mono text-[10px] text-blue-400 uppercase">Auto-fixing...</span>
                  </div>
                </div>
              )}
            </div>

            {/* Job Status */}
            {currentJob && (
              <div className="p-3 border-t border-zinc-800">
                <p className="font-mono text-[10px] text-zinc-500 uppercase tracking-widest mb-2">
                  Current Job
                </p>
                <div className="space-y-1">
                  <div className="flex items-center gap-2">
                    <span className="font-mono text-[10px] text-zinc-500">ID:</span>
                    <span className="font-mono text-xs text-zinc-300">{currentJob?.id?.slice(0, 8) || "..."}</span>
                  </div>
                  <div className="flex items-center gap-2">
                    <span className="font-mono text-[10px] text-zinc-500">Status:</span>
                    <span className={`status-badge ${currentJob.status}`}>
                      {currentJob.status}
                    </span>
                  </div>
                  {buildPassed !== null && (
                    <div className="flex items-center gap-2">
                      <span className="font-mono text-[10px] text-zinc-500">Build:</span>
                      {buildPassed ? (
                        <span className="flex items-center gap-1 text-emerald-400">
                          <CheckCircle2 className="w-3 h-3" />
                          <span className="font-mono text-[10px]">PASSED</span>
                        </span>
                      ) : (
                        <span className="flex items-center gap-1 text-red-400">
                          <XCircle className="w-3 h-3" />
                          <span className="font-mono text-[10px]">FAILED</span>
                        </span>
                      )}
                    </div>
                  )}
                </div>
              </div>
            )}
          </div>

          {/* Main Content Area */}
          <div className="col-span-7 flex flex-col">
            {/* Prompt Input */}
            <div className="p-4 border-b border-zinc-800">
              <div className="flex gap-2">
                <div className="flex-1 relative">
                  <Terminal className="absolute left-3 top-1/2 -translate-y-1/2 w-4 h-4 text-zinc-500" />
                  <textarea
                    data-testid="prompt-input"
                    className="terminal-input w-full h-24 pl-10 pr-4 py-3 font-mono text-sm text-zinc-200 resize-none rounded-sm"
                    placeholder="Describe your project... (e.g., 'Create a Windows Forms calculator app in C#')"
                    value={prompt}
                    onChange={(e) => setPrompt(e.target.value)}
                    disabled={isRunning}
                  />
                </div>
                <div className="flex flex-col gap-2">
                  <Button
                    data-testid="run-button"
                    onClick={handleRunClick}
                    disabled={isRunning || !prompt.trim()}
                    className="btn-sharp bg-white text-black hover:bg-zinc-200 h-10 px-4 font-mono font-medium"
                  >
                    {isRunning ? (
                      <Loader2 className="w-4 h-4 animate-spin mr-2" />
                    ) : (
                      <Play className="w-4 h-4 mr-2" />
                    )}
                    {isRunning ? "RUNNING" : "RUN"}
                  </Button>
                  <Tooltip>
                    <TooltipTrigger asChild>
                      <Button
                        data-testid="execute-button"
                        onClick={handleExecute}
                        disabled={!canExecute || isExecuting}
                        className="btn-sharp bg-emerald-600 hover:bg-emerald-500 text-white h-10 px-4 font-mono"
                      >
                        {isExecuting ? (
                          <Loader2 className="w-4 h-4 animate-spin mr-2" />
                        ) : (
                          <PlayCircle className="w-4 h-4 mr-2" />
                        )}
                        EXEC
                      </Button>
                    </TooltipTrigger>
                    <TooltipContent>
                      <p>Execute generated code</p>
                    </TooltipContent>
                  </Tooltip>
                  <Tooltip>
                    <TooltipTrigger asChild>
                      <Button
                        data-testid="debug-button"
                        onClick={handleDebug}
                        disabled={!currentJob || isExecuting}
                        variant="outline"
                        className="btn-sharp border-amber-500/50 text-amber-400 hover:bg-amber-500/20 h-10 px-4 font-mono"
                      >
                        {isExecuting ? (
                          <Loader2 className="w-4 h-4 animate-spin mr-2" />
                        ) : (
                          <Bug className="w-4 h-4 mr-2" />
                        )}
                        DEBUG
                      </Button>
                    </TooltipTrigger>
                    <TooltipContent>
                      <p>Re-run build and execution to debug issues</p>
                    </TooltipContent>
                  </Tooltip>
                  <Tooltip>
                    <TooltipTrigger asChild>
                      <Button
                        data-testid="export-button"
                        onClick={handleExport}
                        disabled={!currentJob || fileCount === 0}
                        variant="outline"
                        className={`btn-sharp border-zinc-700 text-zinc-300 hover:bg-zinc-800 h-10 px-4 font-mono ${
                          buildPassed === false ? 'border-amber-500/50' : ''
                        }`}
                      >
                        <Download className="w-4 h-4 mr-2" />
                        ZIP
                        {buildPassed === false && (
                          <AlertTriangle className="w-3 h-3 ml-1 text-amber-400" />
                        )}
                      </Button>
                    </TooltipTrigger>
                    <TooltipContent>
                      <p>{buildPassed === false ? 'Download (build incomplete)' : 'Download project as ZIP'}</p>
                    </TooltipContent>
                  </Tooltip>
                  <Tooltip>
                    <TooltipTrigger asChild>
                      <Button
                        data-testid="save-template-button"
                        onClick={() => setShowSaveTemplateDialog(true)}
                        disabled={!currentJob || fileCount === 0}
                        variant="outline"
                        className="btn-sharp border-amber-500/50 text-amber-400 hover:bg-amber-500/20 h-10 px-4 font-mono"
                      >
                        <Star className="w-4 h-4 mr-2" />
                        SAVE
                      </Button>
                    </TooltipTrigger>
                    <TooltipContent>
                      <p>Save as template with rating</p>
                    </TooltipContent>
                  </Tooltip>
                  <Tooltip>
                    <TooltipTrigger asChild>
                      <Button
                        data-testid="templates-button"
                        onClick={() => setShowTemplates(!showTemplates)}
                        variant="outline"
                        className={`btn-sharp border-zinc-700 text-zinc-300 hover:bg-zinc-800 h-10 px-4 font-mono ${
                          showTemplates ? 'bg-purple-500/20 border-purple-500/50 text-purple-400' : ''
                        }`}
                      >
                        <BookOpen className="w-4 h-4 mr-2" />
                        {templates.length > 0 ? templates.length : ''}
                      </Button>
                    </TooltipTrigger>
                    <TooltipContent>
                      <p>{templates.length} saved templates</p>
                    </TooltipContent>
                  </Tooltip>
                </div>
              </div>
            </div>

            {/* Live Logs */}
            <div className="flex-1 flex flex-col overflow-hidden">
              <div className="px-4 py-2 border-b border-zinc-800 flex items-center gap-2">
                <Activity className="w-4 h-4 text-emerald-400" />
                <span className="font-mono text-[10px] text-zinc-500 uppercase tracking-widest">
                  Live Output
                </span>
                {isRunning && (
                  <span className="font-mono text-[10px] text-emerald-400 ml-auto flex items-center gap-1">
                    <span className="agent-dot active bg-emerald-500" />
                    STREAMING
                  </span>
                )}
                {isAutoFixing && (
                  <span className="font-mono text-[10px] text-blue-400 ml-auto flex items-center gap-1">
                    <Wrench className="w-3 h-3 animate-pulse" />
                    AUTO-FIXING
                  </span>
                )}
              </div>
              <ScrollArea className="flex-1 p-4 bg-[#0c0c0c]" data-testid="logs-panel">
                {logs.length === 0 ? (
                  <div className="text-center py-12">
                    <Terminal className="w-12 h-12 text-zinc-700 mx-auto mb-3" />
                    <p className="font-mono text-xs text-zinc-600">
                      Waiting for input...
                    </p>
                  </div>
                ) : (
                  <div className="space-y-0.5">
                    {logs.map((log, idx) => (
                      <LogEntry key={idx} message={log} />
                    ))}
                    <div ref={logsEndRef} />
                  </div>
                )}
              </ScrollArea>
            </div>

            {/* Build Status Banner */}
            {buildPassed === false && !isRunning && (
              <div className="px-4 py-2 border-t border-amber-500/30 bg-amber-500/10">
                <div className="flex items-center gap-2">
                  <AlertTriangle className="w-4 h-4 text-amber-400" />
                  <span className="font-mono text-xs text-amber-400">
                    Build incomplete - project has compiler errors. Download includes diagnostic report.
                  </span>
                </div>
              </div>
            )}

            {/* Current Task */}
            {currentJob?.current_task && (
              <div className="px-4 py-2 border-t border-zinc-800 bg-zinc-900/50">
                <div className="flex items-center gap-2">
                  <Loader2 className="w-3 h-3 animate-spin text-blue-400" />
                  <span className="font-mono text-xs text-zinc-400">
                    Writing: <span className="text-blue-400">{currentJob.current_task}</span>
                  </span>
                </div>
              </div>
            )}
          </div>

          {/* Right Sidebar - Files & Preview */}
          <div className="col-span-3 border-l border-zinc-800 bg-zinc-950/50 flex flex-col">
            {/* File Tree Header */}
            <div className="p-3 border-b border-zinc-800 flex items-center justify-between">
              <div className="flex items-center gap-2">
                <FolderTree className="w-4 h-4 text-zinc-500" />
                <span className="font-mono text-[10px] text-zinc-500 uppercase tracking-widest">
                  Files
                </span>
              </div>
              <Badge variant="outline" className="font-mono text-[10px]">
                {fileCount}
              </Badge>
            </div>

            {/* File Tree */}
            <ScrollArea className="h-48 border-b border-zinc-800" data-testid="file-tree">
              {fileCount === 0 ? (
                <div className="p-4 text-center">
                  <Folder className="w-8 h-8 text-zinc-700 mx-auto mb-2" />
                  <p className="font-mono text-xs text-zinc-600">
                    No files yet
                  </p>
                </div>
              ) : (
                <div className="py-1">
                  {fileTree.map((item, idx) => (
                    <FileTreeItem
                      key={`${item.path}-${idx}`}
                      {...item}
                      selectedFile={selectedFile}
                      onSelect={handleFileSelect}
                    />
                  ))}
                </div>
              )}
            </ScrollArea>

            {/* Code Preview */}
            <div className="flex-1 flex flex-col overflow-hidden">
              <div className="px-3 py-2 border-b border-zinc-800 flex items-center gap-2">
                <FileCode className="w-4 h-4 text-zinc-500" />
                <span className="font-mono text-[10px] text-zinc-500 uppercase tracking-widest truncate">
                  {selectedFile || "Preview"}
                </span>
              </div>
              <ScrollArea className="flex-1 bg-[#0c0c0c]" data-testid="code-preview">
                {selectedFile ? (
                  <pre className="code-block p-3 text-zinc-300">{fileContent}</pre>
                ) : (
                  <div className="p-4 text-center">
                    <Code2 className="w-8 h-8 text-zinc-700 mx-auto mb-2" />
                    <p className="font-mono text-xs text-zinc-600">
                      Select a file to preview
                    </p>
                  </div>
                )}
              </ScrollArea>
            </div>

            {/* Validation Warnings */}
            {currentJob?.error && (
              <div className="p-3 border-t border-zinc-800 bg-amber-500/10">
                <div className="flex items-start gap-2">
                  <AlertTriangle className="w-4 h-4 text-amber-400 flex-shrink-0 mt-0.5" />
                  <p className="font-mono text-xs text-amber-400">
                    {currentJob.error}
                  </p>
                </div>
              </div>
            )}
          </div>
        </div>

        {/* Execution Dialog */}
        <ExecutionDialog 
          open={showExecutionDialog}
          onClose={() => setShowExecutionDialog(false)}
          result={executionResult}
        />

        {/* Project Choice Dialog */}
        <ProjectChoiceDialog
          open={showProjectChoiceDialog}
          onClose={() => setShowProjectChoiceDialog(false)}
          onNewProject={startNewProject}
          onExtendProject={extendProject}
        />

        {/* Build Warning Dialog */}
        <BuildWarningDialog
          open={showBuildWarningDialog}
          onClose={() => setShowBuildWarningDialog(false)}
          onDownload={handleDownloadWithAcknowledgment}
          warningData={buildWarningData}
        />

        {/* Save Template Dialog */}
        <SaveTemplateDialog
          open={showSaveTemplateDialog}
          onClose={() => setShowSaveTemplateDialog(false)}
          onSave={handleSaveTemplate}
          projectPrompt={currentJob?.prompt}
        />

        {/* Templates Panel */}
        {showTemplates && (
          <div className="fixed right-0 top-0 h-full w-80 bg-zinc-900 border-l border-zinc-700 shadow-2xl z-50 flex flex-col">
            <div className="p-4 border-b border-zinc-700 flex items-center justify-between">
              <div className="flex items-center gap-2">
                <BookOpen className="w-5 h-5 text-purple-400" />
                <span className="font-mono font-bold text-sm">Templates</span>
                <Badge variant="outline" className="text-[10px]">{templates.length}</Badge>
              </div>
              <Button 
                size="sm" 
                variant="ghost" 
                onClick={() => setShowTemplates(false)}
                className="h-8 w-8 p-0"
              >
                <XCircle className="w-4 h-4 text-zinc-400" />
              </Button>
            </div>
            <ScrollArea className="flex-1 p-4">
              {templates.length === 0 ? (
                <div className="text-center py-8">
                  <BookOpen className="w-12 h-12 text-zinc-700 mx-auto mb-3" />
                  <p className="font-mono text-xs text-zinc-500">No templates saved yet</p>
                  <p className="font-mono text-[10px] text-zinc-600 mt-1">
                    Generate a project and click SAVE to create a template
                  </p>
                </div>
              ) : (
                <div className="space-y-3">
                  {templates.map((template) => (
                    <TemplateCard
                      key={template.id}
                      template={template}
                      onUse={handleUseTemplate}
                      onDelete={handleDeleteTemplate}
                    />
                  ))}
                </div>
              )}
            </ScrollArea>
          </div>
        )}

        <Toaster 
          position="bottom-right" 
          toastOptions={{
            style: {
              background: "#18181b",
              color: "#fafafa",
              border: "1px solid #27272a",
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: "12px",
            },
          }}
        />
      </div>
    </TooltipProvider>
  );
}

export default App;
