import { createRoot } from 'react-dom/client';
import '../shared/styles.css';
import { ClientApp } from './ClientApp';
import { IconDefaults } from '../shared/icons';

createRoot(document.getElementById('root')!).render(
  <IconDefaults>
    <ClientApp />
  </IconDefaults>,
);
