import { Box, List, ListItemButton, ListItemIcon, ListItemText, Stack, Typography } from '@mui/material';
import MailOutlined from '@mui/icons-material/MailOutlined';
import ScheduleOutlined from '@mui/icons-material/ScheduleOutlined';
import PeopleAltOutlined from '@mui/icons-material/PeopleAltOutlined';
import StorageOutlined from '@mui/icons-material/StorageOutlined';
import BackupOutlined from '@mui/icons-material/BackupOutlined';
import VpnKeyOutlined from '@mui/icons-material/VpnKeyOutlined';
import { NavLink, Outlet } from 'react-router-dom';

const reminderSections = [
  { path: 'jobs', label: 'Jobs', icon: ScheduleOutlined },
  { path: 'smtp', label: 'SMTP settings', icon: MailOutlined },
];

export function Settings({ showReminders, showDatabase }: { showReminders: boolean; showDatabase: boolean }) {
  const sections = [
    { path: 'users', label: 'Users', icon: PeopleAltOutlined },
    { path: 'backups', label: 'Backups', icon: BackupOutlined },
    { path: 'integrations', label: 'Integrations', icon: VpnKeyOutlined },
    ...(showReminders ? reminderSections : []),
    ...(showDatabase ? [{ path: 'database', label: 'Database', icon: StorageOutlined }] : []),
  ];
  return <Stack spacing={2}>
    <Typography variant="h1">Settings</Typography>
    <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'minmax(0, 1fr)', sm: '180px minmax(0, 1fr)' }, gap: { xs: 2, sm: 3 } }}>
      <List component="nav" aria-label="Settings sections" disablePadding sx={{
        borderRight: { sm: 1 }, borderBottom: { xs: 1, sm: 0 }, borderColor: 'divider',
        pr: { sm: 2 }, pb: { xs: 1, sm: 0 },
      }}>
        {sections.map(({ path, label, icon: Icon }) => <ListItemButton key={path} component={NavLink} to={path} end sx={{
          borderRadius: 1, '&.active': { bgcolor: 'action.selected', color: 'primary.main' },
        }}>
          <ListItemIcon sx={{ minWidth: 36, color: 'inherit' }}><Icon fontSize="small" /></ListItemIcon>
          <ListItemText primary={label} />
        </ListItemButton>)}
      </List>
      <Box sx={{ minWidth: 0 }}><Outlet /></Box>
    </Box>
  </Stack>;
}