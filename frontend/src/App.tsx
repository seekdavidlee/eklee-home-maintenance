import { useEffect, useState } from 'react';
import { useIsAuthenticated, useMsal } from '@azure/msal-react';
import { AccountInfo, InteractionRequiredAuthError } from '@azure/msal-browser';
import { Button, Checkbox, Dropdown, Input, Option, Spinner, Textarea } from '@fluentui/react-components';
import {
  Archive,
  ArrowLeft,
  CalendarDays,
  Check,
  ChevronRight,
  CircleHelp,
  Clock3,
  House,
  LayoutDashboard,
  LogOut,
  MoreHorizontal,
  Pencil,
  Plus,
  RefreshCw,
  Settings2,
  Sparkles,
  Trash2,
  Wrench,
  X,
} from 'lucide-react';
import * as api from './api';
import type { LogInput, MaintenanceLogEntry, MaintenanceStatus, MaintenanceTask, RecurrenceUnit, TaskInput } from './types';

const scope = import.meta.env.VITE_AZURE_AD_API_SCOPE || (import.meta.env.VITE_AZURE_AD_CLIENT_ID ? `api://${import.meta.env.VITE_AZURE_AD_CLIENT_ID}/access_as_user` : undefined);
const units: RecurrenceUnit[] = ['Days', 'Weeks', 'Months', 'Years'];

const previewTasks: MaintenanceTask[] = [
  {
    id: 'preview-hvac', name: 'Replace HVAC filter', description: 'Keep the upstairs air clean and the system moving well.', category: 'HVAC', interval: { every: 3, unit: 'Months' },
    lastCompletedUtc: '2026-05-27T12:00:00Z', nextDueUtc: '2026-08-27T12:00:00Z', status: 'DueSoon', isActive: true,
    customFields: { Size: '20 x 25 x 1', Brand: 'Nordic Pure' }, createdUtc: '2026-01-10T12:00:00Z', updatedUtc: '2026-06-02T12:00:00Z', eTag: 'preview-1',
  },
  {
    id: 'preview-softener', name: 'Refill water softener', description: 'Top up before the brine tank drops below half full.', category: 'Water', interval: { every: 6, unit: 'Weeks' },
    lastCompletedUtc: '2026-07-28T12:00:00Z', nextDueUtc: '2026-09-08T12:00:00Z', status: 'UpToDate', isActive: true,
    customFields: { Product: 'Solar salt crystals' }, createdUtc: '2026-01-10T12:00:00Z', updatedUtc: '2026-07-28T12:00:00Z', eTag: 'preview-2',
  },
  {
    id: 'preview-gutters', name: 'Clean rain gutters', description: 'Clear leaves and check the downspouts after the season changes.', category: 'Exterior', interval: { every: 6, unit: 'Months' },
    lastCompletedUtc: null, nextDueUtc: null, status: 'Never', isActive: true, customFields: {}, createdUtc: '2026-01-10T12:00:00Z', updatedUtc: '2026-01-10T12:00:00Z', eTag: 'preview-3',
  },
];

function App({ authEnabled }: { authEnabled: boolean }) {
  if (authEnabled) {
    return <AuthenticatedApp />;
  }

  return <MaintenanceApp preview />;
}

function AuthenticatedApp() {
  const { instance, accounts } = useMsal();
  const isAuthenticated = useIsAuthenticated();
  const [accessToken, setAccessToken] = useState<string>();
  const account = accounts[0];

  async function signIn() {
    await instance.loginPopup({ scopes: scope ? [scope] : [] });
  }

  useEffect(() => {
    if (!isAuthenticated || !account || !scope) return;
    const apiScope = scope;

    async function getToken() {
      try {
        const result = await instance.acquireTokenSilent({ scopes: [apiScope], account });
        setAccessToken(result.accessToken);
      } catch (error) {
        if (error instanceof InteractionRequiredAuthError) {
          const result = await instance.acquireTokenPopup({ scopes: [apiScope] });
          setAccessToken(result.accessToken);
        }
      }
    }

    void getToken();
  }, [account, instance, isAuthenticated]);

  if (!isAuthenticated) {
    return <SignInScreen onSignIn={signIn} />;
  }

  if (!scope || !accessToken) {
    return <LoadingScreen label="Connecting to your home" />;
  }

  return <MaintenanceApp accessToken={accessToken} account={account} onSignOut={() => void instance.logoutPopup()} />;
}

function SignInScreen({ onSignIn }: { onSignIn: () => Promise<void> }) {
  return (
    <main className="auth-screen">
      <div className="auth-mark"><House size={24} strokeWidth={1.8} /></div>
      <p className="eyebrow">HOME MAINTENANCE</p>
      <h1>Keep the small things<br /><em>in order.</em></h1>
      <p className="auth-copy">A quiet place for the recurring work that keeps your home feeling like home.</p>
      <Button appearance="primary" size="large" icon={<ArrowLeft size={17} className="flip-horizontal" />} onClick={() => void onSignIn()}>
        Sign in to continue
      </Button>
      <p className="auth-note">Private to your household</p>
    </main>
  );
}

function LoadingScreen({ label }: { label: string }) {
  return <main className="loading-screen"><Spinner size="medium" /><p>{label}</p></main>;
}

function MaintenanceApp({ accessToken, account, onSignOut, preview = false }: { accessToken?: string; account?: AccountInfo; onSignOut?: () => void; preview?: boolean }) {
  const [tasks, setTasks] = useState<MaintenanceTask[]>(preview ? previewTasks : []);
  const [loading, setLoading] = useState(!preview);
  const [error, setError] = useState<string>();
  const [activeView, setActiveView] = useState<'dashboard' | 'settings'>('dashboard');
  const [selectedTask, setSelectedTask] = useState<MaintenanceTask>();
  const [editingTask, setEditingTask] = useState<MaintenanceTask | 'new'>();
  const [notice, setNotice] = useState<string>();

  async function refreshTasks() {
    if (preview) return;
    setLoading(true);
    setError(undefined);
    try {
      setTasks(await api.getTasks(accessToken));
    } catch (requestError) {
      setError(requestError instanceof Error ? requestError.message : 'Could not load your tasks.');
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => { void refreshTasks(); }, []);

  async function handleSave(input: TaskInput) {
    if (editingTask === 'new') {
      if (preview) {
        const now = new Date().toISOString();
        setTasks(current => [...current, { ...input, id: crypto.randomUUID(), lastCompletedUtc: null, nextDueUtc: null, status: 'Never', createdUtc: now, updatedUtc: now, eTag: 'preview-new' }]);
      } else {
        await api.createTask(input, accessToken);
        await refreshTasks();
      }
      setNotice('Task added to your home list.');
    } else if (editingTask) {
      if (preview) {
        setTasks(current => current.map(task => task.id === editingTask.id ? { ...task, ...input, updatedUtc: new Date().toISOString() } : task));
      } else {
        await api.updateTask(editingTask.id, input, editingTask.eTag ?? '', accessToken);
        await refreshTasks();
      }
      setNotice('Task details updated.');
    }
    setEditingTask(undefined);
  }

  async function handleDelete(task: MaintenanceTask) {
    if (!window.confirm(`Delete “${task.name}” and its history?`)) return;
    if (preview) setTasks(current => current.filter(item => item.id !== task.id));
    else {
      await api.deleteTask(task.id, accessToken);
      await refreshTasks();
    }
    setSelectedTask(undefined);
    setNotice('Task removed.');
  }

  async function handleLog(task: MaintenanceTask, input: LogInput) {
    if (preview) {
      const completedUtc = input.completedUtc ? new Date(input.completedUtc).toISOString() : new Date().toISOString();
      setTasks(current => current.map(item => item.id === task.id ? { ...item, lastCompletedUtc: completedUtc, status: 'UpToDate', nextDueUtc: addInterval(new Date(completedUtc), item.interval).toISOString() } : item));
    } else {
      await api.createLog(task.id, input, accessToken);
      await refreshTasks();
    }
    setSelectedTask(undefined);
    setNotice(`Marked ${task.name.toLowerCase()} as complete.`);
  }

  useEffect(() => {
    if (!notice) return;
    const timer = window.setTimeout(() => setNotice(undefined), 3500);
    return () => window.clearTimeout(timer);
  }, [notice]);

  const activeTasks = tasks.filter(task => task.isActive);
  const stats = {
    total: activeTasks.length,
    dueSoon: activeTasks.filter(task => task.status === 'DueSoon').length,
    overdue: activeTasks.filter(task => task.status === 'Overdue').length,
    never: activeTasks.filter(task => task.status === 'Never').length,
  };
  const firstName = account?.name?.split(' ')[0] ?? 'there';

  return (
    <div className="app-shell">
      <aside className="sidebar">
        <div className="brand"><span className="brand-icon"><House size={19} /></span><span>Home Maintenance</span></div>
        <div className="sidebar-rule" />
        <p className="nav-label">Your home</p>
        <nav>
          <button className={`nav-item ${activeView === 'dashboard' ? 'active' : ''}`} onClick={() => setActiveView('dashboard')}><LayoutDashboard size={17} />Overview</button>
          <button className={`nav-item ${activeView === 'settings' ? 'active' : ''}`} onClick={() => setActiveView('settings')}><Settings2 size={17} />Preferences</button>
        </nav>
        <div className="sidebar-bottom">
          <div className="season-note"><Sparkles size={16} /><span><strong>Ready for fall?</strong><br />A good time to check outdoor tasks.</span></div>
          {onSignOut && <button className="signout" onClick={onSignOut}><LogOut size={15} />Sign out</button>}
        </div>
      </aside>
      <main className="main-content">
        <header className="topbar">
          <div className="mobile-brand"><span className="brand-icon"><House size={17} /></span>Home Maintenance</div>
          <div className="topbar-actions">
            {preview && <span className="preview-pill">Preview mode</span>}
            <button className="icon-button" title="Help"><CircleHelp size={19} /></button>
            <div className="avatar">{firstName.slice(0, 1).toUpperCase()}</div>
          </div>
        </header>
        {error && <div className="error-banner"><span>{error}</span><button onClick={() => void refreshTasks()}><RefreshCw size={15} /> Try again</button></div>}
        {activeView === 'settings' ? <SettingsView /> : (
          <>
            <section className="welcome-row">
              <div><p className="eyebrow">SATURDAY, AUGUST 22, 2026</p><h1>Good morning, {firstName}.</h1><p className="lede">A little attention now keeps bigger jobs away later.</p></div>
              <Button appearance="primary" icon={<Plus size={17} />} onClick={() => setEditingTask('new')}>Add task</Button>
            </section>
            <section className="stat-strip" aria-label="Task summary">
              <Stat value={stats.total} label="Active tasks" accent="ink" />
              <Stat value={stats.dueSoon} label="Due this week" accent="amber" />
              <Stat value={stats.overdue} label="Need attention" accent="coral" />
              <Stat value={stats.never} label="Never logged" accent="sage" />
            </section>
            <section className="section-heading"><div><p className="eyebrow">MAINTENANCE PLAN</p><h2>Things to keep an eye on</h2></div><button className="text-button" onClick={() => void refreshTasks()}><RefreshCw size={15} /> Refresh</button></section>
            {loading ? <div className="empty-state"><Spinner size="medium" /><p>Gathering your home list...</p></div> : activeTasks.length === 0 ? <EmptyState onAdd={() => setEditingTask('new')} /> : <TaskGrid tasks={activeTasks} onDone={task => setSelectedTask(task)} onEdit={task => setEditingTask(task)} onHistory={task => setSelectedTask(task)} />}
            {tasks.some(task => !task.isActive) && <section className="archived-note"><Archive size={17} /><span>{tasks.filter(task => !task.isActive).length} archived task(s) hidden from your plan.</span></section>}
          </>
        )}
      </main>
      {editingTask && <TaskEditor task={editingTask === 'new' ? undefined : editingTask} onClose={() => setEditingTask(undefined)} onSave={handleSave} />}
      {selectedTask && <TaskDetail task={selectedTask} preview={preview} accessToken={accessToken} onClose={() => setSelectedTask(undefined)} onDone={handleLog} onDelete={handleDelete} />}
      {notice && <div className="toast"><Check size={17} />{notice}</div>}
    </div>
  );
}

function Stat({ value, label, accent }: { value: number; label: string; accent: string }) {
  return <div className={`stat stat-${accent}`}><strong>{value}</strong><span>{label}</span></div>;
}

function TaskGrid({ tasks, onDone, onEdit, onHistory }: { tasks: MaintenanceTask[]; onDone: (task: MaintenanceTask) => void; onEdit: (task: MaintenanceTask) => void; onHistory: (task: MaintenanceTask) => void }) {
  return <div className="task-grid">{tasks.map(task => <TaskCard key={task.id} task={task} onDone={() => onDone(task)} onEdit={() => onEdit(task)} onHistory={() => onHistory(task)} />)}</div>;
}

function TaskCard({ task, onDone, onEdit, onHistory }: { task: MaintenanceTask; onDone: () => void; onEdit: () => void; onHistory: () => void }) {
  const status = statusCopy(task.status);
  return <article className={`task-card status-${task.status.toLowerCase()}`}>
    <div className="task-card-top"><span className="category">{task.category || 'General'}</span><button className="icon-button" title="Edit task" onClick={onEdit}><MoreHorizontal size={19} /></button></div>
    <div className="task-title-row"><span className="task-symbol"><Wrench size={18} /></span><div><h3>{task.name}</h3><p>{task.description || 'No description yet.'}</p></div></div>
    <div className="task-date"><span className="date-icon"><CalendarDays size={16} /></span><div><small>{task.status === 'Never' ? 'No completion logged' : task.status === 'Overdue' ? 'Was due' : 'Next due'}</small><strong>{task.status === 'Never' ? 'Whenever you are ready' : formatDate(task.nextDueUtc || task.lastCompletedUtc)}</strong></div></div>
    <div className="task-footer"><span className={`status-badge ${status.className}`}><span className="status-dot" />{status.label}</span><button className="history-link" onClick={onHistory}>History <ChevronRight size={14} /></button></div>
    <Button className="done-button" appearance="secondary" icon={<Check size={16} />} onClick={onDone}>Mark done</Button>
  </article>;
}

function statusCopy(status: MaintenanceStatus) {
  return { Never: { label: 'Not started', className: 'badge-never' }, UpToDate: { label: 'On track', className: 'badge-good' }, DueSoon: { label: 'Due soon', className: 'badge-soon' }, Overdue: { label: 'Overdue', className: 'badge-overdue' } }[status];
}

function EmptyState({ onAdd }: { onAdd: () => void }) {
  return <div className="empty-state"><span className="empty-icon"><Wrench size={23} /></span><h3>Your home list is empty</h3><p>Add the first recurring task you want to remember.</p><Button appearance="primary" icon={<Plus size={16} />} onClick={onAdd}>Add a task</Button></div>;
}

function TaskEditor({ task, onClose, onSave }: { task?: MaintenanceTask; onClose: () => void; onSave: (input: TaskInput) => Promise<void> }) {
  const [name, setName] = useState(task?.name ?? '');
  const [description, setDescription] = useState(task?.description ?? '');
  const [category, setCategory] = useState(task?.category ?? '');
  const [every, setEvery] = useState(String(task?.interval.every ?? 1));
  const [unit, setUnit] = useState<RecurrenceUnit>(task?.interval.unit ?? 'Months');
  const [isActive, setIsActive] = useState(task?.isActive ?? true);
  const [fields, setFields] = useState(Object.entries(task?.customFields ?? {}));
  const [saving, setSaving] = useState(false);
  const [formError, setFormError] = useState<string>();

  function updateField(index: number, position: 0 | 1, value: string) {
    setFields(current => current.map((field, fieldIndex) => fieldIndex === index ? (position === 0 ? [value, field[1]] : [field[0], value]) : field));
  }

  async function submit(event: React.FormEvent) {
    event.preventDefault();
    if (!name.trim() || Number(every) < 1) { setFormError('Give this task a name and a recurrence interval.'); return; }
    setSaving(true);
    try {
      await onSave({ name: name.trim(), description, category, interval: { every: Number(every), unit }, isActive, customFields: Object.fromEntries(fields.filter(([key]) => key.trim()).map(([key, value]) => [key.trim(), value])) });
    } catch (error) {
      setFormError(error instanceof Error ? error.message : 'Could not save this task.');
    } finally { setSaving(false); }
  }

  return <div className="modal-backdrop"><section className="drawer" role="dialog" aria-modal="true" aria-labelledby="editor-title"><div className="drawer-header"><div><p className="eyebrow">{task ? 'EDIT TASK' : 'NEW TASK'}</p><h2 id="editor-title">{task ? 'Shape the details' : 'Add a recurring task'}</h2></div><button className="icon-button" title="Close" onClick={onClose}><X size={20} /></button></div><form onSubmit={submit} className="editor-form">
    <label>Task name<Input value={name} onChange={event => setName(event.target.value)} placeholder="e.g. Test smoke detectors" autoFocus /></label>
    <label>Description<span className="optional">Optional</span><Textarea value={description} onChange={event => setDescription(event.target.value)} placeholder="What does this task involve?" resize="vertical" /></label>
    <div className="form-row"><label>Category<span className="optional">Optional</span><Input value={category} onChange={event => setCategory(event.target.value)} placeholder="e.g. Safety" /></label><label>Repeats every<div className="interval-input"><Input type="number" min="1" value={every} onChange={event => setEvery(event.target.value)} /><Dropdown value={unit} selectedOptions={[unit]} onOptionSelect={(_, data) => setUnit(data.optionValue as RecurrenceUnit)}><Option value="Days">Days</Option><Option value="Weeks">Weeks</Option><Option value="Months">Months</Option><Option value="Years">Years</Option></Dropdown></div></label></div>
    <div className="custom-fields"><div className="field-heading"><div><label>Custom details</label><span className="helper">Optional key/value details for this task</span></div><button type="button" className="add-field" onClick={() => setFields(current => [...current, ['', '']])}><Plus size={14} />Add field</button></div>{fields.map((field, index) => <div className="field-row" key={`${index}-${field[0]}`}><Input aria-label="Field name" value={field[0]} onChange={event => updateField(index, 0, event.target.value)} placeholder="Name" /><Input aria-label="Field value" value={field[1]} onChange={event => updateField(index, 1, event.target.value)} placeholder="Value" /><button type="button" className="icon-button" title="Remove field" onClick={() => setFields(current => current.filter((_, fieldIndex) => fieldIndex !== index))}><X size={16} /></button></div>)}</div>
    <Checkbox checked={isActive} onChange={(_, data) => setIsActive(Boolean(data.checked))} label="Keep this task in my active plan" />
    {formError && <p className="form-error">{formError}</p>}
    <div className="drawer-actions"><Button type="button" appearance="secondary" onClick={onClose}>Cancel</Button><Button type="submit" appearance="primary" disabled={saving}>{saving ? <Spinner size="tiny" /> : task ? 'Save changes' : 'Add task'}</Button></div>
  </form></section></div>;
}

function TaskDetail({ task, preview, accessToken, onClose, onDone, onDelete }: { task: MaintenanceTask; preview: boolean; accessToken?: string; onClose: () => void; onDone: (task: MaintenanceTask, input: LogInput) => Promise<void>; onDelete: (task: MaintenanceTask) => Promise<void> }) {
  const [logs, setLogs] = useState<MaintenanceLogEntry[]>([]);
  const [loading, setLoading] = useState(!preview);
  const [notes, setNotes] = useState('');
  const [completedDate, setCompletedDate] = useState(new Date().toISOString().slice(0, 10));
  const [saving, setSaving] = useState(false);
  useEffect(() => { if (!preview) void api.getLogs(task.id, accessToken).then(setLogs).finally(() => setLoading(false)); }, [accessToken, preview, task.id]);
  async function markDone(event: React.FormEvent) { event.preventDefault(); setSaving(true); try { await onDone(task, { completedUtc: completedDate, notes, customFields: {} }); } finally { setSaving(false); } }
  return <div className="modal-backdrop"><section className="drawer detail-drawer" role="dialog" aria-modal="true" aria-labelledby="detail-title"><div className="drawer-header"><div><p className="eyebrow">{task.category || 'GENERAL'} / HISTORY</p><h2 id="detail-title">{task.name}</h2></div><button className="icon-button" title="Close" onClick={onClose}><X size={20} /></button></div><div className="detail-summary"><span className={`large-status status-${task.status.toLowerCase()}`}><span className="status-dot" />{statusCopy(task.status).label}</span><span className="detail-recurrence"><Clock3 size={15} /> Every {task.interval.every} {task.interval.unit.toLowerCase()}</span></div><form className="quick-log" onSubmit={markDone}><div><label>Record a completion</label><span className="helper">Set the date and leave a note for future you.</span></div><Input type="date" value={completedDate} onChange={event => setCompletedDate(event.target.value)} /><Input value={notes} onChange={event => setNotes(event.target.value)} placeholder="Optional note" /><Button type="submit" appearance="primary" icon={<Check size={16} />} disabled={saving}>Mark done</Button></form><div className="history-list"><div className="field-heading"><div><p className="eyebrow">COMPLETION HISTORY</p><h3>{logs.length ? `${logs.length} recorded ${logs.length === 1 ? 'completion' : 'completions'}` : 'No completions yet'}</h3></div></div>{loading ? <Spinner size="small" /> : logs.length ? logs.slice().reverse().map(log => <div className="log-item" key={log.id}><span className="log-check"><Check size={14} /></span><div><strong>{formatDate(log.completedUtc)}</strong><p>{log.notes || 'Completed without a note.'}</p></div></div>) : <p className="muted">Your first completion will appear here.</p>}</div><div className="detail-footer"><button className="danger-button" onClick={() => void onDelete(task)}><Trash2 size={15} />Delete task</button><button className="text-button" onClick={onClose}>Close</button></div></section></div>;
}

function SettingsView() {
  return <section className="settings-view"><p className="eyebrow">PREFERENCES</p><h1>Make it feel like yours.</h1><p className="lede">A few thoughtful defaults keep Home Maintenance out of the way.</p><div className="settings-list"><div className="settings-row"><div><strong>Due soon window</strong><p>Show a task as due soon before its actual due date.</p></div><span className="setting-value">7 days</span></div><div className="settings-row"><div><strong>Time zone</strong><p>Dates are displayed in your local time.</p></div><span className="setting-value">Local time</span></div><div className="settings-row"><div><strong>Account</strong><p>Your maintenance data belongs only to your signed-in account.</p></div><span className="setting-value">Private</span></div></div></section>;
}

function formatDate(value?: string | null) {
  if (!value) return 'Not scheduled';
  return new Intl.DateTimeFormat('en-US', { month: 'short', day: 'numeric', year: 'numeric' }).format(new Date(value));
}

function addInterval(value: Date, interval: MaintenanceTask['interval']) {
  const nextDue = new Date(value);
  if (interval.unit === 'Days') nextDue.setDate(nextDue.getDate() + interval.every);
  if (interval.unit === 'Weeks') nextDue.setDate(nextDue.getDate() + interval.every * 7);
  if (interval.unit === 'Months') nextDue.setMonth(nextDue.getMonth() + interval.every);
  if (interval.unit === 'Years') nextDue.setFullYear(nextDue.getFullYear() + interval.every);
  return nextDue;
}

export default App;
