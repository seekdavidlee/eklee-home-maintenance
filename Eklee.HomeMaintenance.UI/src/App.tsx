import { useCallback, useState } from 'react';
import { AuthenticatedTemplate, MsalProvider } from '@azure/msal-react';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { CssBaseline, ThemeProvider } from '@mui/material';
import type { Session } from './auth/session';
import { SessionContext } from './auth/context';
import { AccessBoundary } from './auth/AccessBoundary';
import { AccessGate } from './auth/AccessGate';
import { useAccess } from './auth/accessContext';
import { createApiClient } from './services/apiClient';
import { createApi } from './services/api';
import { ActivityLookup } from './services/activityLookup';
import { RuntimeContext, useRuntime } from './services/Runtime';
import { useResource } from './services/useResource';
import { AppLayout } from './components/Layout/AppLayout';
import { Failure, Loading, NotFound } from './components/States';
import { Activities } from './pages/Activities';
import { Dashboard } from './pages/Dashboard';
import { ActivityDetails } from './pages/ActivityDetails';
import { EditEquipment, EquipmentList, NewEquipment } from './pages/Equipment';
import { Users } from './pages/Users';
import { Jobs, SmtpSettingsPanel } from './pages/Jobs';
import { Settings } from './pages/Settings';
import { Database } from './pages/Database';
import { Backups } from './pages/Backups';
import { Integrations } from './pages/Integrations';
import { theme } from './theme';

export function App({ session }: { session: Session }) {
  const [services] = useState(() => {
    const api = createApi(createApiClient(session));
    return { api, lookup: new ActivityLookup(api) };
  });
  const [revision, setRevision] = useState(0);
  const changed = useCallback((activities = false) => {
    if (activities) services.lookup.invalidate();
    setRevision(value => value + 1);
  }, [services]);
  const routes = <RuntimeContext.Provider value={{ ...services, revision, changed }}>
    <BrowserRouter><AppRoutes /></BrowserRouter>
  </RuntimeContext.Provider>;
  const renderAccess = (content: React.ReactNode) => <SessionContext.Provider value={session}>
    <AccessBoundary><AccessGate api={services.api}>{content}</AccessGate></AccessBoundary>
  </SessionContext.Provider>;
  return <ThemeProvider theme={theme}><CssBaseline />
    {import.meta.env.VITE_RUNNER_E2E === 'true' ? renderAccess(routes) :
      <MsalProvider instance={session.instance}>
        {renderAccess(<AuthenticatedTemplate>{routes}</AuthenticatedTemplate>)}
      </MsalProvider>}
  </ThemeProvider>;
}

export function AppRoutes() {
  const access = useAccess();
  const { api, revision } = useRuntime();
  const feature = useResource(`reminder-status:${revision}`, api.getReminderStatus, true);
  const admin = access?.role === 'Admin';
  const showDatabase = admin && access.devMode === true;
  const jobsEnabled = !feature.error && feature.data?.enabled === true;
  const reminderSettings = (content: React.ReactNode) => feature.error ? <Failure error={feature.error} retry={feature.retry} /> : jobsEnabled
    ? content : feature.loading ? <Loading label="Loading settings" /> : <NotFound />;
  return <Routes>
    <Route element={<AppLayout showSettings={admin} />}>
      <Route index element={<Dashboard />} />
      <Route path="activities" element={<Activities />} />
      <Route path="activities/:id" element={<ActivityDetails showReminders={jobsEnabled && feature.data?.smtpConfigured === true} />} />
      <Route path="equipment" element={<EquipmentList />} />
      <Route path="equipment/new" element={<NewEquipment />} />
      <Route path="equipment/:id" element={<EditEquipment />} />
      <Route path="users" element={<Navigate to="/settings/users" replace />} />
      <Route path="jobs" element={<Navigate to="/settings/jobs" replace />} />
      <Route path="settings" element={admin ? <Settings showReminders={jobsEnabled} showDatabase={showDatabase} /> : <NotFound />}>
        <Route index element={feature.loading ? <Loading label="Loading settings" /> : <Navigate to={jobsEnabled ? 'jobs' : 'users'} replace />} />
        <Route path="users" element={<Users />} />
        <Route path="backups" element={<Backups />} />
        <Route path="integrations" element={<Integrations />} />
        <Route path="jobs" element={reminderSettings(<Jobs />)} />
        <Route path="smtp" element={reminderSettings(<SmtpSettingsPanel />)} />
        <Route path="database" element={showDatabase ? <Database /> : <NotFound />} />
      </Route>
      <Route path="*" element={<NotFound />} />
    </Route>
  </Routes>;
}