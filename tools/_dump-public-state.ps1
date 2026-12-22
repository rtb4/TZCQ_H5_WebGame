$mysql = 'J:\TZCQ_H5_WebGame\.mysql\mysql-8.0.29-winx64\bin\mysql.exe'
& $mysql --host=127.0.0.1 --port=3306 --user=root --password=123456 --database=tzcq_local --table -e "SHOW TABLES LIKE 'PublicState%'; SHOW TABLES LIKE 'firstach%';"
& $mysql --host=127.0.0.1 --port=3306 --user=root --password=123456 --database=tzcq_local --table -e "SELECT COUNT(*) AS snapshots FROM PublicStateSnapshot;"
& $mysql --host=127.0.0.1 --port=3306 --user=root --password=123456 --database=tzcq_local --table -e "SELECT Id,ServerId,StateKind,SnapshotId,CommitKey,LEFT(GraphHash,16) AS Hash FROM firstachievementpublicinfo;"
& $mysql --host=127.0.0.1 --port=3306 --user=root --password=123456 --database=tzcq_local --table -e "SELECT Id,ServerId,StateKind,SnapshotId,LEFT(CommitKey,12) AS CommitKey FROM PublicStateCommitInfo;"
