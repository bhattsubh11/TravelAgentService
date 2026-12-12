# Deployment and CI/CD Guide

| Item | Value |
| --- | --- |
| Purpose | Put the UI and the middle tier on a server. Automate tests and releases. |
| Status | Proposed. Not tested. The new files in this guide are not in the repositories yet. |
| Style | ASD-STE100 (Simplified Technical English). |
| Related files | [`compose.yaml`](../compose.yaml), [`ci.yml`](../.github/workflows/ci.yml), [`README.md`](../README.md) |

## Terms

| Term | Meaning |
| --- | --- |
| **UI** | The React application (repository `TravelAgent`). |
| **Middle tier** | The four .NET services (repository `TravelAgentService`). |
| **Gateway** | The entry point of the middle tier, on port `8080`. |
| **Server** | A Linux virtual machine (VM, or VPS) that runs the application. |
| **Domain** | The public name of the application. This guide uses `travel.example.com`. |
| **Caddy** | A web server. It gives HTTPS, serves the UI, and sends API calls to the Gateway. |
| **CI** | Continuous Integration. A computer builds and tests each change. |
| **CD** | Continuous Deployment. A computer sends a tested change to the Server. |
| **Pipeline** | The automatic sequence of CI and CD. |
| **Workflow** | A file in `.github/workflows/` that describes a Pipeline. |
| **Runner** | The temporary GitHub machine that runs a Workflow. |
| **Secret** | A password or key that GitHub keeps outside the code. |

## 1. Limits of this release

Use this release as a private demo only.

| Limit | Effect |
| --- | --- |
| The UI does not read job status or results yet. | A user can create a job, but cannot see the result. |
| Research and web search are mock functions. | The data is not real. |
| The application has no user accounts. | Caddy asks for one shared password. |

## 2. System

```
Browser --HTTPS--> Caddy --/api--> Gateway --> Business Service --> Database Service --> PostgreSQL
                     |                                        \--> External Gateway
                     +-- UI files
```

Only Caddy accepts connections from the internet.

## 3. Pipeline

```
Push --> GitHub Actions --> Build and test --fail--> Stop. The Server does not change.
                                 |
                               pass
                                 |
                  Pull request --+--> Stop.
                  Push to main --+--> Deploy to the Server.
```

| Repository | CI today | CD today |
| --- | --- | --- |
| `TravelAgentService` | Yes (`ci.yml`) | No |
| `TravelAgent` | No | No |

## 4. Before you start

| # | Task |
| --- | --- |
| 1 | Revoke the OpenAI key that is in your local provider configuration file. |
| 2 | Commit and push the changes in the two repositories. |
| 3 | Buy a Server. Recommended: Ubuntu 24.04, 2 vCPU, 8 GB RAM. |
| 4 | Buy a Domain. |
| 5 | Add a DNS `A` record. Point the Domain to the IP address of the Server. |
| 6 | Open ports 22, 80, and 443 in the provider firewall. Close all other ports. |

## 5. Add the server files to the middle tier

Add these files to the repository `TravelAgentService`. Commit them.

### 5.1 `compose.prod.yaml`

```yaml
services:
  gateway:
    ports: !reset []
    environment:
      ASPNETCORE_FORWARDEDHEADERS_ENABLED: "true"
      Cors__AllowedOrigins__0: https://${DOMAIN}
  caddy:
    image: caddy:2
    ports: ["80:80", "443:443"]
    environment:
      DOMAIN: ${DOMAIN}
      BASIC_AUTH_HASH: ${BASIC_AUTH_HASH}
    volumes:
      - ./Caddyfile:/etc/caddy/Caddyfile:ro
      - ./ui:/srv/ui:ro
      - caddy-data:/data
    depends_on: [gateway]
    networks: [coupletravel-network]
    restart: unless-stopped
volumes:
  caddy-data:
```

| Setting | Reason |
| --- | --- |
| `ports: !reset []` | Removes the public port of the Gateway. |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | The rate limit counts each visitor, not Caddy. |

### 5.2 `Caddyfile`

```
{$DOMAIN} {
    basic_auth {
        demo {$BASIC_AUTH_HASH}
    }
    handle /api/* {
        reverse_proxy gateway:8080
    }
    handle {
        root * /srv/ui
        try_files {path} /index.html
        file_server
    }
}
```

### 5.3 `.gitignore`

Add this line:

```
ui/
```

## 6. Prepare the Server (one time)

Do these steps manually. Automate only a procedure that works manually.

1. Connect with SSH.
2. Install Docker Engine and the Compose plugin. Use the official Docker instructions.
3. Install `git` and `rsync`.
4. Create a user with the name `deploy`. Add this user to the `docker` group.
5. Sign in as `deploy`. Do all the next steps as this user.
6. Clone the middle tier. A private repository needs a read-only deploy key.

   ```bash
   git clone https://github.com/bhattsubh11/TravelAgentService.git
   cd TravelAgentService
   ```

7. Create the folder for the UI files. Do this before the first start.

   ```bash
   mkdir ui
   ```

8. Create the provider configuration.

   ```bash
   cp config/appsettings.ExternalGateway.example.json config/appsettings.ExternalGateway.local.json
   ```

9. Make a password hash.

   ```bash
   docker run --rm -it caddy:2 caddy hash-password
   ```

10. Create the file `.env`. Keep the single quotation marks around the hash.

    ```
    COMPOSE_FILE=compose.yaml:compose.prod.yaml
    DOMAIN=travel.example.com
    POSTGRES_PASSWORD=<strong password without a semicolon>
    BASIC_AUTH_HASH='<hash from step 9>'
    ```

11. Start the application.

    ```bash
    docker compose up -d --build --wait
    ```

**Caution:** Set `POSTGRES_PASSWORD` before the first start. A later change in `.env` does not change the database password.

## 7. Connect GitHub to the Server

1. On your computer, make an SSH key for the Pipeline only. Do not set a passphrase.

   ```powershell
   ssh-keygen -t ed25519 -f deploy_key
   ```

2. Add the content of `deploy_key.pub` to `/home/deploy/.ssh/authorized_keys` on the Server.
3. Run `ssh-keyscan travel.example.com`. Compare the key with the key of your Server.
4. In each repository, open **Settings > Secrets and variables > Actions**. Add these values:

| Name | Type | Value | Repository |
| --- | --- | --- | --- |
| `SSH_KEY` | Secret | Content of `deploy_key` | Both |
| `SSH_HOST` | Secret | `travel.example.com` | Both |
| `SSH_USER` | Secret | `deploy` | Both |
| `SSH_KNOWN_HOSTS` | Secret | Output of step 3 | Both |
| `API_URL` | Variable | `https://travel.example.com` | UI only |

5. Delete the two key files from your computer. Do not commit them.

## 8. Middle tier Pipeline

Add this job below `jobs:` in `.github/workflows/ci.yml`. Keep the job `verify`.

```yaml
  deploy:
    needs: verify
    if: github.event_name == 'push' && github.ref == 'refs/heads/main'
    concurrency: production
    runs-on: ubuntu-latest
    env:
      SSH_KEY: ${{ secrets.SSH_KEY }}
      SSH_KNOWN_HOSTS: ${{ secrets.SSH_KNOWN_HOSTS }}
      TARGET: ${{ secrets.SSH_USER }}@${{ secrets.SSH_HOST }}
    steps:
      - name: Prepare SSH
        run: |
          mkdir -p ~/.ssh
          printf '%s\n' "$SSH_KEY" > ~/.ssh/id_ed25519
          chmod 600 ~/.ssh/id_ed25519
          printf '%s\n' "$SSH_KNOWN_HOSTS" > ~/.ssh/known_hosts
      - name: Deploy
        run: ssh "$TARGET" "cd TravelAgentService && git pull --ff-only && docker compose up -d --build --wait"
```

| Line | Function |
| --- | --- |
| `needs: verify` | Deploys only after the tests pass. |
| `if:` | Deploys only a push to `main`. |
| `concurrency:` | Runs one deployment at a time. |

## 9. UI Pipeline

Create `.github/workflows/ui.yml` in the repository `TravelAgent`.

```yaml
name: ui
on: [push, pull_request]
jobs:
  verify-and-deploy:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-node@v4
        with:
          node-version: 22
          cache: npm
      - run: npm ci
      - run: npm run typecheck
      - run: npm run lint
      - run: npm test
      - run: npm run build
        env:
          VITE_API_BASE_URL: ${{ vars.API_URL }}
      - name: Deploy
        if: github.event_name == 'push' && github.ref == 'refs/heads/main'
        env:
          SSH_KEY: ${{ secrets.SSH_KEY }}
          SSH_KNOWN_HOSTS: ${{ secrets.SSH_KNOWN_HOSTS }}
          TARGET: ${{ secrets.SSH_USER }}@${{ secrets.SSH_HOST }}
        run: |
          mkdir -p ~/.ssh
          printf '%s\n' "$SSH_KEY" > ~/.ssh/id_ed25519
          chmod 600 ~/.ssh/id_ed25519
          printf '%s\n' "$SSH_KNOWN_HOSTS" > ~/.ssh/known_hosts
          rsync -az --delete dist/ "$TARGET:TravelAgentService/ui/"
```

## 10. Daily procedure

1. Make a branch.

   ```bash
   git switch -c my-change
   ```

2. Change the code.
3. Commit and push.

   ```bash
   git add <files>
   git commit -m "Describe the change"
   git push -u origin my-change
   ```

4. Open a pull request.
5. Wait until the checks pass.
6. Merge the pull request. The Pipeline deploys the change.
7. Do the checks in Section 11.

## 11. Checks after a deployment

| Check | Expected result |
| --- | --- |
| Open `https://travel.example.com`. | The browser asks for the password. Then the UI opens. |
| Open `https://travel.example.com/api/v1/countries`. | A list of five countries. |
| Run `docker compose ps` on the Server. | All services are running. |

## 12. Failures and recovery

| Symptom | Action |
| --- | --- |
| A check is red. | Open the failed step. Read the first error. |
| The deploy step cannot connect. | Check the Secrets and port 22. |
| `git pull` fails on the Server. | Run `git status`. Do not edit tracked files on the Server. |
| A service does not start. | Run `docker compose logs <service>`. |
| A release is bad. | Run `git revert <commit>`. Push to `main`. |

**Caution:** `git revert` does not reverse a database migration.

## 13. Database backup

Make a backup each day and before a release that has a migration.

```bash
docker compose exec -T postgres pg_dump -U coupletravel --clean --if-exists coupletravel > backup.sql
```

Copy the backup to a different machine. Test the restore procedure on a test server.

## 14. Later work

| # | Task |
| --- | --- |
| 1 | Complete UI Cycles 3 to 6. |
| 2 | Add user accounts and job owner checks. |
| 3 | Replace the mock research and search functions. |
| 4 | Evaluate Kubernetes only if one Server is not sufficient. |
