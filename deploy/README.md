# Running DearMemory on a server

One Ubuntu 24.04 server on Amazon Lightsail (London) runs everything: Caddy serves the website and HTTPS, passes `/api` to the API, and PostgreSQL and the uploaded files are on the same machine.

## Set up the server, once

1. In Lightsail, create an instance: region **London**, **Linux**, **OS only**, **Ubuntu 24.04**, the 4 GB plan. Use a name such as `dearmemory`.
2. Under **Networking**, attach a static IP, and add a firewall rule for **HTTPS (443)**. Keep SSH (22) and HTTP (80). Open nothing else.
3. Turn on **automatic snapshots** for the instance.
4. Create a **private** Lightsail bucket in London for backups, and an access key for it.
5. In Dynadot, point `dearmemoryng.com` and `www` to the static IP. HTTPS starts only after this works.
6. Download the instance's SSH key from Lightsail. In PowerShell, from the repository folder:

   ```powershell
   scp -i path\to\key.pem -r deploy ubuntu@SERVER_IP:
   ssh -i path\to\key.pem ubuntu@SERVER_IP
   ```

7. On the server:

   ```bash
   sudo bash deploy/setup.sh dearmemoryng.com
   sudo nano /etc/keepsake/keepsake.env    # Paystack, mailbox and first admin
   sudo nano /etc/keepsake/backup.env      # bucket name and access key
   ```

   The script makes the database password and the login signing key itself. It can be run again safely: it keeps settings, data and files.

8. In GitHub, **Settings, Secrets and variables, Actions**, add three repository secrets:

   | Secret | Value |
   | --- | --- |
   | `DEPLOY_HOST` | The static IP |
   | `DEPLOY_SSH_KEY` | Output of `sudo cat /root/keepsake-release-key` |
   | `DEPLOY_HOST_KEY` | Output of `cut -d' ' -f1,2 /etc/ssh/ssh_host_ed25519_key.pub` |

   Then delete the key from the server: `sudo rm /root/keepsake-release-key`. This key can only send a release; it cannot open a shell.

## Release a version

On GitHub, open **Actions, Release to dearmemoryng.com, Run workflow**. It tests and builds `main` and sends it to the server, which saves the database, installs the version and checks that it starts. If it does not start, the previous version is put back and the run fails.

After the first release, sign in as the first admin, then empty `SeedAdmin__Email` and `SeedAdmin__Password` and run `sudo systemctl restart keepsake-api`.

The website calls the address in `VITE_API_BASE_URL`, which is set in `.github/workflows/deploy.yml`.

## Backups

Every night at 02:30 West Africa Time the database and all uploaded files are copied to the bucket. Database copies, and files that were deleted or replaced on the site, are kept for 30 days. The server also keeps its own database copies for a week.

```bash
sudo keepsake-backup                                        # back up now
systemctl status keepsake-backup                            # did the last one work?
sudo keepsake-restore /var/backups/keepsake/FILE.dump       # replace the database
```

To bring files back, copy `files/` from the bucket to `/var/lib/keepsake` and run `sudo chown -R keepsake:keepsake /var/lib/keepsake`.

Nobody is told when a backup fails, so check it weekly.

## Look after it

```bash
journalctl -u keepsake-api -n 100      # the API's messages
journalctl -u caddy -n 100             # HTTPS and web server messages
df -h /                                # free disk space; photos use most of it
sudo systemctl restart keepsake-api    # after a settings change
```

Ubuntu installs security updates by itself. Restart the server now and then so that they all take effect.
