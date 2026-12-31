# Adding new PHP, MySQL, Apache and phpMyAdmin versions

Every version lives in its own folder inside the DevYar folder. Adding a version means putting
its folder there; nothing has to be installed in Windows.

## PHP

**From the app (easiest):** *PHP* tab, *Download a new version*, pick one. It comes from
windows.php.net and its SHA-256 is checked. Then click the version to use it.

**By hand:**

1. Download the **Thread Safe**, **x64**, ZIP build from https://windows.php.net/download/
2. Unpack it into `bin\php\`, keeping the folder name, for example
   `bin\php\php-8.6.1-Win32-vs18-x64\` (`php.exe` must be directly inside it).
3. Restart DevYar (tray icon, *Exit*, then open it again) and pick it on the *PHP* tab.

The Non Thread Safe build does not work: Apache needs `php8apache2_4.dll`, which only the
Thread Safe build has. Newer PHP versions may need a newer Visual C++ Redistributable.

### Extensions

*PHP* tab, *Extensions*: switch them on and off. *Add from file* takes a `php_name.dll` or a zip;
*Get more from php.net* downloads the build that matches the PHP in use. An extension PHP cannot
load is switched off again automatically.

## MySQL

**Back up first** (*Tools* tab, *Databases*). A newer MySQL upgrades your database files and the
old version may not be able to open them again.

1. Download the Windows (x86, 64-bit) **ZIP Archive** from https://dev.mysql.com/downloads/mysql/
   (not the MSI installer, not the debug package). *No thanks, just start my download* works
   without an account.
2. Unpack it into `bin\mysql\`, for example `bin\mysql\mysql-8.4.13-winx64\`
   (`bin\mysqld.exe` must be inside that folder).
3. Restart DevYar, then *Server* tab, *Versions*, *MySQL*: pick the new one.

Stay on the same LTS line (8.4.x) unless you need something newer. To run a new major version
with an empty database, set `mysql_data=data\mysql-9` in `devyar.ini` before starting it.

## Apache

1. Download the Win64 zip from https://www.apachelounge.com/download/
2. Unpack the `Apache24` folder inside it into `bin\apache\` and rename it to something with the
   version, for example `bin\apache\httpd-2.4.72-Win64\`.
3. Restart DevYar, then *Server* tab, *Versions*, *Apache*.

## phpMyAdmin

Click *Update* on the phpMyAdmin card, or unpack a release from https://www.phpmyadmin.net/downloads/
into `apps\phpmyadmin\` and set `phpmyadmin=<folder name>` in `devyar.ini`.

## Which version is in use

`devyar.ini` next to `DevYar.exe` records it (`php=`, `mysql=`, `apache=`, `phpmyadmin=`).
Delete a line and the newest installed version is picked at the next start.
