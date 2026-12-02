import { useState } from 'react';
import { AppBar, Box, Button, Container, IconButton, Menu, MenuItem, Stack, Toolbar, Tooltip, Typography } from '@mui/material';
import HomeOutlined from '@mui/icons-material/HomeOutlined';
import HistoryOutlined from '@mui/icons-material/HistoryOutlined';
import Logout from '@mui/icons-material/Logout';
import MenuIcon from '@mui/icons-material/Menu';
import { NavLink, Outlet } from 'react-router-dom';
import { useSession } from '../../auth/context';

export function AppLayout() {
  const { session, interacting } = useSession();
  const [anchor, setAnchor] = useState<HTMLElement | null>(null);
  return <>
    <AppBar position="static" color="inherit" elevation={1} sx={{ borderBottom: 1, borderColor: 'divider' }}>
      <Toolbar sx={{ gap: 1.5, flexWrap: 'wrap', py: 1 }}>
        <HomeOutlined color="primary" />
        <Typography variant="h3" component="span" sx={{ flex: 1, minWidth: 0 }}>Home Maintenance</Typography>
        <Tooltip title="Navigation"><IconButton aria-label="Navigation" aria-controls={anchor ? 'mobile-navigation' : undefined} aria-expanded={Boolean(anchor)} onClick={event => setAnchor(event.currentTarget)} sx={{ display: { xs: 'inline-flex', sm: 'none' } }}><MenuIcon /></IconButton></Tooltip>
        <Tooltip title="Sign out"><IconButton aria-label="Sign out" disabled={interacting} onClick={() => { void session.interact(true); }}><Logout /></IconButton></Tooltip>
      </Toolbar>
    </AppBar>
    <Stack component="nav" aria-label="Main navigation" direction="row" spacing={1} sx={{ display: { xs: 'none', sm: 'flex' }, px: 3, py: 1, borderBottom: 1, borderColor: 'divider' }}>
      <Button component={NavLink} to="/" end startIcon={<HomeOutlined />} sx={{ '&.active': { bgcolor: 'action.selected' } }}>Activities</Button>
      <Button component={NavLink} to="/maintenance-entries" startIcon={<HistoryOutlined />} sx={{ '&.active': { bgcolor: 'action.selected' } }}>Maintenance History</Button>
    </Stack>
    <Menu id="mobile-navigation" anchorEl={anchor} open={Boolean(anchor)} onClose={() => setAnchor(null)}>
      <MenuItem component={NavLink} to="/" onClick={() => setAnchor(null)}><HomeOutlined sx={{ mr: 1 }} />Activities</MenuItem>
      <MenuItem component={NavLink} to="/maintenance-entries" onClick={() => setAnchor(null)}><HistoryOutlined sx={{ mr: 1 }} />Maintenance History</MenuItem>
    </Menu>
    <Container component="main" maxWidth="lg" sx={{ p: { xs: 2, sm: 3 }, minWidth: 0 }}>
      <Box sx={{ minWidth: 0 }}><Outlet /></Box>
    </Container>
  </>;
}