import { AppBar, Box, Button, Container, IconButton, Stack, Toolbar, Tooltip, Typography } from '@mui/material';
import HomeOutlined from '@mui/icons-material/HomeOutlined';
import ChecklistOutlined from '@mui/icons-material/ChecklistOutlined';
import Logout from '@mui/icons-material/Logout';
import BuildOutlined from '@mui/icons-material/BuildOutlined';
import PeopleAltOutlined from '@mui/icons-material/PeopleAltOutlined';
import SettingsOutlined from '@mui/icons-material/SettingsOutlined';
import { NavLink, Outlet } from 'react-router-dom';
import { useSession } from '../../auth/context';
import { useAccess } from '../../auth/accessContext';

export function AppLayout({ showSettings = false }: { showSettings?: boolean }) {
  const { session, interacting } = useSession();
  const access = useAccess();
  return <>
    <AppBar position="static" color="inherit" elevation={1} sx={{ borderBottom: 1, borderColor: 'divider' }}>
      <Toolbar sx={{ gap: 1.5, flexWrap: 'wrap', py: 1 }}>
        <HomeOutlined color="primary" />
        <Typography variant="h3" component="span" sx={{ flex: 1, minWidth: 0 }}>Home Maintenance</Typography>
        <Tooltip title="Sign out"><IconButton aria-label="Sign out" disabled={interacting} onClick={() => { void session.interact(true); }}><Logout /></IconButton></Tooltip>
      </Toolbar>
    </AppBar>
    <Stack component="nav" aria-label="Main navigation" direction="row" spacing={1} sx={{ px: { xs: 2, sm: 3 }, py: 1, borderBottom: 1, borderColor: 'divider', flexWrap: 'wrap' }}>
      <Button component={NavLink} to="/" end startIcon={<HomeOutlined />} sx={{ '&.active': { bgcolor: 'action.selected' } }}>Dashboard</Button>
      <Button component={NavLink} to="/activities" startIcon={<ChecklistOutlined />} sx={{ '&.active': { bgcolor: 'action.selected' } }}>Activities</Button>
      <Button component={NavLink} to="/equipment" startIcon={<BuildOutlined />} sx={{ '&.active': { bgcolor: 'action.selected' } }}>Equipment</Button>
      {access?.role === 'Admin' && <Button component={NavLink} to="/users" startIcon={<PeopleAltOutlined />} sx={{ '&.active': { bgcolor: 'action.selected' } }}>Users</Button>}
      {showSettings && <Button component={NavLink} to="/settings" startIcon={<SettingsOutlined />} sx={{ '&.active': { bgcolor: 'action.selected' } }}>Settings</Button>}
    </Stack>
    <Container component="main" maxWidth="lg" sx={{ p: { xs: 2, sm: 3 }, minWidth: 0 }}>
      <Box sx={{ minWidth: 0 }}><Outlet /></Box>
    </Container>
  </>;
}