import { createRoot } from 'react-dom/client';
import '../shared/styles.css';
import { AdminApp } from './AdminApp';

createRoot(document.getElementById('root')!).render(<AdminApp />);
