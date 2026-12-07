import { createRoot } from 'react-dom/client';
import '../shared/styles.css';
import { AdminApp } from './AdminApp';
import { IconDefaults } from '../shared/icons';

createRoot(document.getElementById('root')!).render(
  <IconDefaults>
    <AdminApp />
  </IconDefaults>,
);
