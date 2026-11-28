import express from 'express';
import fs from 'fs';
import http from 'http';
import path from 'path';
import { Server as SocketIOServer } from 'socket.io';
import { configManager } from './configManager';
import { atemManager } from './atemManager';
import { AppConfig } from './types';

const PUBLIC_DIR = process.env.MVO_PUBLIC_DIR || path.resolve(__dirname, '..', 'public');

const app = express();

// Middleware
app.use(express.json());
app.use(
  express.static(PUBLIC_DIR, {
    etag: false,
    lastModified: false,
    setHeaders: (res) => {
      res.setHeader('Cache-Control', 'no-store, no-cache, must-revalidate, proxy-revalidate');
      res.setHeader('Pragma', 'no-cache');
      res.setHeader('Expires', '0');
    }
  })
);

// Serve Socket.io browser client cleanly in both dev/CLI and Node.js SEA portable builds
const PORTABLE_SOCKET_IO_CLIENT = path.join(PUBLIC_DIR, 'vendor', 'socket.io.js');
const DEV_SOCKET_IO_CLIENT = path.resolve(__dirname, '..', 'node_modules', 'socket.io', 'client-dist', 'socket.io.js');

app.get('/vendor/socket.io.js', (_req, res) => {
  const clientPath = fs.existsSync(PORTABLE_SOCKET_IO_CLIENT)
    ? PORTABLE_SOCKET_IO_CLIENT
    : DEV_SOCKET_IO_CLIENT;
  if (!fs.existsSync(clientPath)) {
    res.status(404).type('text/plain').send('socket.io.js not found');
    return;
  }
  res.setHeader('Content-Type', 'application/javascript; charset=utf-8');
  res.setHeader('Cache-Control', 'no-store, no-cache, must-revalidate, proxy-revalidate');
  res.sendFile(clientPath);
});

// Routes
app.get('/', (_req, res) => {
  res.setHeader('Cache-Control', 'no-store, no-cache, must-revalidate, proxy-revalidate');
  res.sendFile(path.join(PUBLIC_DIR, 'index.html'));
});

app.get('/out', (_req, res) => {
  res.setHeader('Cache-Control', 'no-store, no-cache, must-revalidate, proxy-revalidate');
  res.sendFile(path.join(PUBLIC_DIR, 'out.html'));
});

app.get('/key', (_req, res) => {
  res.setHeader('Cache-Control', 'no-store, no-cache, must-revalidate, proxy-revalidate');
  res.sendFile(path.join(PUBLIC_DIR, 'key.html'));
});

// REST API endpoints
app.get('/api/state', (_req, res) => {
  res.json(atemManager.getStatePayload());
});

app.get('/api/config', (_req, res) => {
  res.json(configManager.getConfig());
});

app.post('/api/config', (req, res) => {
  const previousConfig = configManager.getConfig();
  const updatedConfig = configManager.updateConfig(req.body);

  if (
    updatedConfig.mockMode !== previousConfig.mockMode ||
    (!updatedConfig.mockMode && updatedConfig.atemIp !== previousConfig.atemIp)
  ) {
    if (updatedConfig.mockMode) {
      console.log('[Server] Switched to Mock Mode');
      atemManager.broadcastState();
    } else {
      console.log(`[Server] Reconnecting ATEM to IP: ${updatedConfig.atemIp}`);
      atemManager.connectToAtem(updatedConfig.atemIp);
    }
  } else {
    atemManager.broadcastState();
  }

  res.json({ success: true, config: updatedConfig });
});

let server: http.Server | null = null;
let io: SocketIOServer | null = null;
let stateUpdateHandler: ((payload: unknown) => void) | null = null;

export function startServer(portOverride?: number): Promise<{ port: number }> {
  if (server && server.listening) {
    const addr = server.address();
    const port = typeof addr === 'object' && addr ? addr.port : configManager.getConfig().port || 3000;
    return Promise.resolve({ port });
  }

  const config = configManager.getConfig();
  const PORT =
    typeof portOverride === 'number' && !Number.isNaN(portOverride)
      ? portOverride
      : process.env.PORT
        ? parseInt(process.env.PORT, 10)
        : config.port || 3000;

  return new Promise((resolve, reject) => {
    const httpServer = http.createServer(app);
    const socketServer = new SocketIOServer(httpServer, {
      serveClient: false,
      cors: {
        origin: '*',
        methods: ['GET', 'POST']
      }
    });

    // Socket.io Events
    socketServer.on('connection', (socket) => {
      // Immediately emit current state to newly connected client
      socket.emit('stateUpdate', atemManager.getStatePayload());

      // Handle config updates from Control Panel
      socket.on('updateConfig', (partialConfig: Partial<AppConfig>) => {
        const previousConfig = configManager.getConfig();
        const updatedConfig = configManager.updateConfig(partialConfig);

        const ipChanged = updatedConfig.atemIp !== previousConfig.atemIp;
        const mockChanged = updatedConfig.mockMode !== previousConfig.mockMode;

        if (mockChanged || (!updatedConfig.mockMode && ipChanged)) {
          if (updatedConfig.mockMode) {
            atemManager.broadcastState();
          } else {
            atemManager.connectToAtem(updatedConfig.atemIp);
          }
        } else {
          atemManager.broadcastState();
        }
      });

      // Mock Control events (Simulation Mode)
      socket.on('setMockLayout', (layout: number) => {
        atemManager.setMockLayout(layout);
      });

      socket.on('setMockTally', (data: { programInput: number; previewInput: number }) => {
        atemManager.setMockTally(data.programInput, data.previewInput);
      });

      socket.on('setMockSource', (data: { windowIndex: number; sourceId: number }) => {
        atemManager.setMockWindowSource(data.windowIndex, data.sourceId);
      });

      // Toggle Hide Label for a specific window
      socket.on('toggleWindowLabel', (windowIndex: number) => {
        const cfg = configManager.getConfig();
        const hidden = new Set(cfg.hiddenWindows || []);
        if (hidden.has(windowIndex)) {
          hidden.delete(windowIndex);
        } else {
          hidden.add(windowIndex);
        }
        configManager.updateConfig({ hiddenWindows: Array.from(hidden) });
        atemManager.broadcastState();
      });

      // Force reload all connected /out views
      socket.on('reloadOutput', () => {
        socketServer.emit('reloadOutput');
      });
    });

    // Relay ATEM state changes to all connected Socket.io clients
    stateUpdateHandler = (payload: unknown) => {
      socketServer.emit('stateUpdate', payload);
    };
    atemManager.on('stateUpdate', stateUpdateHandler);

    httpServer.once('error', (err) => {
      if (stateUpdateHandler) {
        atemManager.off('stateUpdate', stateUpdateHandler);
        stateUpdateHandler = null;
      }
      socketServer.close();
      reject(err);
    });

    httpServer.listen(PORT, () => {
      server = httpServer;
      io = socketServer;
      console.log(`====================================================`);
      console.log(` ATEM Multiview Overlay (MVO) running on port ${PORT}`);
      console.log(` Control Panel: http://localhost:${PORT}/`);
      console.log(` Output / Fill: http://localhost:${PORT}/out`);
      console.log(` Key Output:    http://localhost:${PORT}/key`);
      console.log(`====================================================`);
      atemManager.init();
      resolve({ port: PORT });
    });
  });
}

export function stopServer(): Promise<void> {
  return new Promise((resolve) => {
    atemManager.stop();

    if (stateUpdateHandler) {
      atemManager.off('stateUpdate', stateUpdateHandler);
      stateUpdateHandler = null;
    }

    const currentIo = io;
    const currentServer = server;
    io = null;
    server = null;

    if (currentIo) {
      currentIo.disconnectSockets(true);
      currentIo.close();
    }

    if (currentServer) {
      currentServer.closeAllConnections?.();
      currentServer.close(() => {
        console.log('[Server] Stopped cleanly.');
        resolve();
      });
    } else {
      resolve();
    }
  });
}

// Auto-start when run directly via CLI or portable SEA launcher
if (require.main === module || process.env.MVO_AUTOSTART === '1') {
  startServer().catch((err) => {
    console.error('[Server] Failed to start:', err);
    process.exit(1);
  });

  const gracefulShutdown = () => {
    stopServer().finally(() => process.exit(0));
  };
  process.on('SIGINT', gracefulShutdown);
  process.on('SIGTERM', gracefulShutdown);
}
