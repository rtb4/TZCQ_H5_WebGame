-- MySQL dump 10.13  Distrib 8.4.3, for Win64 (x86_64)
--
-- Host: 127.0.0.1    Database: tzcq_local
-- ------------------------------------------------------
-- Server version	8.4.3

/*!40101 SET @OLD_CHARACTER_SET_CLIENT=@@CHARACTER_SET_CLIENT */;
/*!40101 SET @OLD_CHARACTER_SET_RESULTS=@@CHARACTER_SET_RESULTS */;
/*!40101 SET @OLD_COLLATION_CONNECTION=@@COLLATION_CONNECTION */;
/*!50503 SET NAMES utf8mb4 */;
/*!40103 SET @OLD_TIME_ZONE=@@TIME_ZONE */;
/*!40103 SET TIME_ZONE='+00:00' */;
/*!40014 SET @OLD_UNIQUE_CHECKS=@@UNIQUE_CHECKS, UNIQUE_CHECKS=0 */;
/*!40014 SET @OLD_FOREIGN_KEY_CHECKS=@@FOREIGN_KEY_CHECKS, FOREIGN_KEY_CHECKS=0 */;
/*!40101 SET @OLD_SQL_MODE=@@SQL_MODE, SQL_MODE='NO_AUTO_VALUE_ON_ZERO' */;
/*!40111 SET @OLD_SQL_NOTES=@@SQL_NOTES, SQL_NOTES=0 */;

--
-- Table structure for table `countrywarpublicinfo`
--

DROP TABLE IF EXISTS `countrywarpublicinfo`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Seed` bigint DEFAULT NULL,
  `ServerId` int DEFAULT NULL,
  `CommitKey` varchar(255) DEFAULT NULL,
  PRIMARY KEY (`Id`)
) ENGINE=InnoDB AUTO_INCREMENT=1841 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo`
--

LOCK TABLES `countrywarpublicinfo` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo` VALUES (1108,1625881599280203297,1,'7b4912d42a004d95bee62eaa21b631e5'),(1840,1625881599280203297,1,'c1d732a14b2142f8a46c36859502b029');
/*!40000 ALTER TABLE `countrywarpublicinfo` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_bossruns`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_bossruns`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_bossruns` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `Value` varchar(255) DEFAULT NULL,
  `CountryWarPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Id` (`CountryWarPublicInfo_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=13878 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_bossruns`
--

LOCK TABLES `countrywarpublicinfo_bossruns` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_bossruns` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo_bossruns` VALUES (5816,0,'3:1:20261218:31416:12:30',1108),(5817,1,'3:1:20261218:31416:19:00',1108),(5818,2,'3:1:20261219:31436:12:30',1108),(5819,3,'3:1:20261219:31436:19:00',1108),(5820,4,'3:1:20261220:31416:12:30',1108),(5821,5,'3:1:20261220:31416:19:00',1108),(5822,6,'3:1:20261221:31443:12:30',1108),(5823,7,'3:1:20261221:31443:19:00',1108),(5824,8,'3:1:20261222:31411:12:30',1108),(5825,9,'3:1:20261222:31411:19:00',1108),(13866,0,'3:1:20261218:31416:12:30',1840),(13867,1,'3:1:20261218:31416:19:00',1840),(13868,2,'3:1:20261219:31436:12:30',1840),(13869,3,'3:1:20261219:31436:19:00',1840),(13870,4,'3:1:20261220:31416:12:30',1840),(13871,5,'3:1:20261220:31416:19:00',1840),(13872,6,'3:1:20261221:31443:12:30',1840),(13873,7,'3:1:20261221:31443:19:00',1840),(13874,8,'3:1:20261222:31411:12:30',1840),(13875,9,'3:1:20261222:31411:19:00',1840),(13876,10,'3:1:20261223:31423:12:30',1840),(13877,11,'3:1:20261223:31423:19:00',1840);
/*!40000 ALTER TABLE `countrywarpublicinfo_bossruns` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_events`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_events`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_events` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `EntryKey` bigint DEFAULT NULL,
  `CountryWarPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Id` (`CountryWarPublicInfo_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=11573 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_events`
--

LOCK TABLES `countrywarpublicinfo_events` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_events` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo_events` VALUES (6442,0,1,1108),(6443,1,2,1108),(6444,2,3,1108),(6445,3,4,1108),(6446,4,5,1108),(6447,5,6,1108),(6448,6,17,1108),(11566,0,1,1840),(11567,1,2,1840),(11568,2,3,1840),(11569,3,4,1840),(11570,4,5,1840),(11571,5,6,1840),(11572,6,17,1840);
/*!40000 ALTER TABLE `countrywarpublicinfo_events` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_events_value`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_events_value`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_events_value` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `EventSequence` bigint DEFAULT NULL,
  `At` bigint DEFAULT NULL,
  `Season` int DEFAULT NULL,
  `Story` int DEFAULT NULL,
  `Kind` varchar(255) DEFAULT NULL,
  `Camp` int DEFAULT NULL,
  `City` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `Position` int DEFAULT NULL,
  `CountryWarPublicInfo_Events_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Events_Id` (`CountryWarPublicInfo_Events_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_events_value`
--

LOCK TABLES `countrywarpublicinfo_events_value` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_events_value` DISABLE KEYS */;
/*!40000 ALTER TABLE `countrywarpublicinfo_events_value` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_events_value_textparts`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_events_value_textparts`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_events_value_textparts` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `Value` varchar(255) DEFAULT NULL,
  `CountryWarPublicInfo_Events_Value_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Events_Value_Id` (`CountryWarPublicInfo_Events_Value_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_events_value_textparts`
--

LOCK TABLES `countrywarpublicinfo_events_value_textparts` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_events_value_textparts` DISABLE KEYS */;
/*!40000 ALTER TABLE `countrywarpublicinfo_events_value_textparts` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_outbox`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_outbox`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_outbox` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `OperationKey` varchar(255) DEFAULT NULL,
  `Kind` varchar(255) DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `AccountId` int DEFAULT NULL,
  `Season` int DEFAULT NULL,
  `SentAt` bigint DEFAULT NULL,
  `Title` varchar(255) DEFAULT NULL,
  `CountryWarPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Id` (`CountryWarPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_outbox`
--

LOCK TABLES `countrywarpublicinfo_outbox` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_outbox` DISABLE KEYS */;
/*!40000 ALTER TABLE `countrywarpublicinfo_outbox` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_outbox_contextparts`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_outbox_contextparts`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_outbox_contextparts` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `Value` varchar(255) DEFAULT NULL,
  `CountryWarPublicInfo_Outbox_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Outbox_Id` (`CountryWarPublicInfo_Outbox_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_outbox_contextparts`
--

LOCK TABLES `countrywarpublicinfo_outbox_contextparts` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_outbox_contextparts` DISABLE KEYS */;
/*!40000 ALTER TABLE `countrywarpublicinfo_outbox_contextparts` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_outbox_rewards`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_outbox_rewards`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_outbox_rewards` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `Type` int DEFAULT NULL,
  `RewardId` int DEFAULT NULL,
  `Count` bigint DEFAULT NULL,
  `CountryWarPublicInfo_Outbox_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Outbox_Id` (`CountryWarPublicInfo_Outbox_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_outbox_rewards`
--

LOCK TABLES `countrywarpublicinfo_outbox_rewards` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_outbox_rewards` DISABLE KEYS */;
/*!40000 ALTER TABLE `countrywarpublicinfo_outbox_rewards` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_plans`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_plans`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_plans` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `EntryKey` varchar(255) DEFAULT NULL,
  `CountryWarPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Id` (`CountryWarPublicInfo_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=26491 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_plans`
--

LOCK TABLES `countrywarpublicinfo_plans` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_plans` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo_plans` VALUES (14636,0,'1:1:20261126',1108),(14637,1,'1:1:20261127',1108),(14638,2,'2:1:20261201',1108),(14639,3,'2:1:20261202',1108),(14640,4,'2:1:20261203',1108),(14641,5,'2:1:20261204',1108),(14642,6,'2:1:20261205',1108),(14643,7,'2:1:20261206',1108),(14644,8,'2:1:20261207',1108),(14645,9,'2:1:20261208',1108),(14646,10,'3:1:20261218',1108),(14647,11,'3:1:20261219',1108),(14648,12,'3:1:20261220',1108),(14649,13,'3:1:20261221',1108),(14650,14,'3:1:20261222',1108),(26474,0,'1:1:20261126',1840),(26475,1,'1:1:20261127',1840),(26476,2,'2:1:20261201',1840),(26477,3,'2:1:20261202',1840),(26478,4,'2:1:20261203',1840),(26479,5,'2:1:20261204',1840),(26480,6,'2:1:20261205',1840),(26481,7,'2:1:20261206',1840),(26482,8,'2:1:20261207',1840),(26483,9,'2:1:20261208',1840),(26484,10,'3:1:20261218',1840),(26485,11,'3:1:20261219',1840),(26486,12,'3:1:20261220',1840),(26487,13,'3:1:20261221',1840),(26488,14,'3:1:20261222',1840),(26489,15,'3:1:20261223',1840),(26490,16,'3:1:20261224',1840);
/*!40000 ALTER TABLE `countrywarpublicinfo_plans` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_plans_value`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_plans_value`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_plans_value` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Season` int DEFAULT NULL,
  `Story` int DEFAULT NULL,
  `Day` int DEFAULT NULL,
  `CountryWarPublicInfo_Plans_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Plans_Id` (`CountryWarPublicInfo_Plans_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=26491 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_plans_value`
--

LOCK TABLES `countrywarpublicinfo_plans_value` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_plans_value` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo_plans_value` VALUES (14636,1,1,20261126,14636),(14637,1,1,20261127,14637),(14638,2,1,20261201,14638),(14639,2,1,20261202,14639),(14641,2,1,20261203,14640),(14643,2,1,20261204,14641),(14644,2,1,20261205,14642),(14646,2,1,20261206,14643),(14648,2,1,20261207,14644),(14650,2,1,20261208,14645),(14652,3,1,20261218,14646),(14654,3,1,20261219,14647),(14656,3,1,20261220,14648),(14658,3,1,20261221,14649),(14660,3,1,20261222,14650),(26474,1,1,20261126,26474),(26475,1,1,20261127,26475),(26476,2,1,20261201,26476),(26477,2,1,20261202,26477),(26478,2,1,20261203,26478),(26479,2,1,20261204,26479),(26480,2,1,20261205,26480),(26481,2,1,20261206,26481),(26482,2,1,20261207,26482),(26483,2,1,20261208,26483),(26484,3,1,20261218,26484),(26485,3,1,20261219,26485),(26486,3,1,20261220,26486),(26487,3,1,20261221,26487),(26488,3,1,20261222,26488),(26489,3,1,20261223,26489),(26490,3,1,20261224,26490);
/*!40000 ALTER TABLE `countrywarpublicinfo_plans_value` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_plans_value_cities`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_plans_value_cities`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_plans_value_cities` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `EntryKey` int DEFAULT NULL,
  `Value` int DEFAULT NULL,
  `CountryWarPublicInfo_Plans_Value_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Plans_Value_Id` (`CountryWarPublicInfo_Plans_Value_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=132451 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_plans_value_cities`
--

LOCK TABLES `countrywarpublicinfo_plans_value_cities` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_plans_value_cities` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo_plans_value_cities` VALUES (73176,0,31415,5,14636),(73177,1,31420,3,14636),(73178,2,31424,4,14636),(73179,3,31442,1,14636),(73180,4,31451,2,14636),(73181,0,31413,4,14637),(73182,1,31415,2,14637),(73183,2,31432,1,14637),(73184,3,31434,5,14637),(73185,4,31437,3,14637),(73186,0,31419,2,14638),(73187,1,31421,1,14638),(73188,2,31423,3,14638),(73189,3,31424,5,14638),(73190,4,31435,4,14638),(73191,0,31414,2,14639),(73192,1,31417,1,14639),(73193,2,31419,5,14639),(73194,3,31422,4,14639),(73195,4,31433,3,14639),(73201,0,31412,1,14641),(73202,1,31417,5,14641),(73203,2,31434,4,14641),(73204,3,31436,2,14641),(73205,4,31451,3,14641),(73211,0,31411,4,14643),(73212,1,31417,3,14643),(73213,2,31419,1,14643),(73214,3,31420,2,14643),(73215,4,31423,5,14643),(73216,0,31414,3,14644),(73217,1,31416,2,14644),(73218,2,31434,4,14644),(73219,3,31437,5,14644),(73220,4,31441,1,14644),(73226,0,31411,4,14646),(73227,1,31414,2,14646),(73228,2,31415,5,14646),(73229,3,31417,3,14646),(73230,4,31421,1,14646),(73236,0,31412,1,14648),(73237,1,31413,5,14648),(73238,2,31424,3,14648),(73239,3,31431,2,14648),(73240,4,31435,4,14648),(73246,0,31414,4,14650),(73247,1,31418,3,14650),(73248,2,31435,2,14650),(73249,3,31442,1,14650),(73250,4,31443,5,14650),(73256,0,31412,5,14652),(73257,1,31416,4,14652),(73258,2,31422,3,14652),(73259,3,31424,1,14652),(73260,4,31436,2,14652),(73266,0,31415,3,14654),(73267,1,31417,2,14654),(73268,2,31431,1,14654),(73269,3,31436,4,14654),(73270,4,31442,5,14654),(73276,0,31414,5,14656),(73277,1,31416,4,14656),(73278,2,31421,2,14656),(73279,3,31441,1,14656),(73280,4,31451,3,14656),(73286,0,31413,1,14658),(73287,1,31422,3,14658),(73288,2,31432,2,14658),(73289,3,31441,5,14658),(73290,4,31443,4,14658),(73296,0,31411,4,14660),(73297,1,31413,1,14660),(73298,2,31422,2,14660),(73299,3,31437,5,14660),(73300,4,31441,3,14660),(132366,0,31415,5,26474),(132367,1,31420,3,26474),(132368,2,31424,4,26474),(132369,3,31442,1,26474),(132370,4,31451,2,26474),(132371,0,31413,4,26475),(132372,1,31415,2,26475),(132373,2,31432,1,26475),(132374,3,31434,5,26475),(132375,4,31437,3,26475),(132376,0,31419,2,26476),(132377,1,31421,1,26476),(132378,2,31423,3,26476),(132379,3,31424,5,26476),(132380,4,31435,4,26476),(132381,0,31414,2,26477),(132382,1,31417,1,26477),(132383,2,31419,5,26477),(132384,3,31422,4,26477),(132385,4,31433,3,26477),(132386,0,31412,1,26478),(132387,1,31417,5,26478),(132388,2,31434,4,26478),(132389,3,31436,2,26478),(132390,4,31451,3,26478),(132391,0,31411,4,26479),(132392,1,31417,3,26479),(132393,2,31419,1,26479),(132394,3,31420,2,26479),(132395,4,31423,5,26479),(132396,0,31414,3,26480),(132397,1,31416,2,26480),(132398,2,31434,4,26480),(132399,3,31437,5,26480),(132400,4,31441,1,26480),(132401,0,31411,4,26481),(132402,1,31414,2,26481),(132403,2,31415,5,26481),(132404,3,31417,3,26481),(132405,4,31421,1,26481),(132406,0,31412,1,26482),(132407,1,31413,5,26482),(132408,2,31424,3,26482),(132409,3,31431,2,26482),(132410,4,31435,4,26482),(132411,0,31414,4,26483),(132412,1,31418,3,26483),(132413,2,31435,2,26483),(132414,3,31442,1,26483),(132415,4,31443,5,26483),(132416,0,31412,5,26484),(132417,1,31416,4,26484),(132418,2,31422,3,26484),(132419,3,31424,1,26484),(132420,4,31436,2,26484),(132421,0,31415,3,26485),(132422,1,31417,2,26485),(132423,2,31431,1,26485),(132424,3,31436,4,26485),(132425,4,31442,5,26485),(132426,0,31414,5,26486),(132427,1,31416,4,26486),(132428,2,31421,2,26486),(132429,3,31441,1,26486),(132430,4,31451,3,26486),(132431,0,31413,1,26487),(132432,1,31422,3,26487),(132433,2,31432,2,26487),(132434,3,31441,5,26487),(132435,4,31443,4,26487),(132436,0,31411,4,26488),(132437,1,31413,1,26488),(132438,2,31422,2,26488),(132439,3,31437,5,26488),(132440,4,31441,3,26488),(132441,0,31414,5,26489),(132442,1,31419,3,26489),(132443,2,31421,1,26489),(132444,3,31423,4,26489),(132445,4,31424,2,26489),(132446,0,31413,4,26490),(132447,1,31419,5,26490),(132448,2,31420,1,26490),(132449,3,31423,2,26490),(132450,4,31451,3,26490);
/*!40000 ALTER TABLE `countrywarpublicinfo_plans_value_cities` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_projections`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_projections`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_projections` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `EntryKey` bigint DEFAULT NULL,
  `CountryWarPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Id` (`CountryWarPublicInfo_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=11573 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_projections`
--

LOCK TABLES `countrywarpublicinfo_projections` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_projections` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo_projections` VALUES (6442,0,1,1108),(6443,1,2,1108),(6444,2,3,1108),(6445,3,4,1108),(6446,4,5,1108),(6447,5,6,1108),(6448,6,17,1108),(11566,0,1,1840),(11567,1,2,1840),(11568,2,3,1840),(11569,3,4,1840),(11570,4,5,1840),(11571,5,6,1840),(11572,6,17,1840);
/*!40000 ALTER TABLE `countrywarpublicinfo_projections` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_projections_value`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_projections_value`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_projections_value` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `At` bigint DEFAULT NULL,
  `Season` int DEFAULT NULL,
  `Story` int DEFAULT NULL,
  `Camp` int DEFAULT NULL,
  `Power` bigint DEFAULT NULL,
  `DisplayedLevel` int DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `CountryWarPublicInfo_Projections_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Projections_Id` (`CountryWarPublicInfo_Projections_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_projections_value`
--

LOCK TABLES `countrywarpublicinfo_projections_value` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_projections_value` DISABLE KEYS */;
/*!40000 ALTER TABLE `countrywarpublicinfo_projections_value` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_seasons`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_seasons`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_seasons` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `EntryKey` int DEFAULT NULL,
  `CountryWarPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Id` (`CountryWarPublicInfo_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=5515 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_seasons`
--

LOCK TABLES `countrywarpublicinfo_seasons` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo_seasons` VALUES (3316,0,1,1108),(3317,1,2,1108),(3318,2,3,1108),(5512,0,1,1840),(5513,1,2,1840),(5514,2,3,1840);
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_seasons_value`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_seasons_value`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_seasons_value` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `InitialAssigned` tinyint(1) DEFAULT NULL,
  `PositionAt` bigint DEFAULT NULL,
  `CountryWarPublicInfo_Seasons_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Seasons_Id` (`CountryWarPublicInfo_Seasons_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=5515 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_seasons_value`
--

LOCK TABLES `countrywarpublicinfo_seasons_value` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo_seasons_value` VALUES (3316,1,1795789800,3316),(3318,1,1796740200,3317),(3320,1,1797863400,3318),(5512,1,1795789800,5512),(5513,1,1796740200,5513),(5514,1,1798036200,5514);
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_seasons_value_assignments`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_seasons_value_assignments`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_seasons_value_assignments` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `EntryKey` bigint DEFAULT NULL,
  `Value` int DEFAULT NULL,
  `CountryWarPublicInfo_Seasons_Value_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Seasons_Value_Id` (`CountryWarPublicInfo_Seasons_Value_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_seasons_value_assignments`
--

LOCK TABLES `countrywarpublicinfo_seasons_value_assignments` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_assignments` DISABLE KEYS */;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_assignments` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_seasons_value_days`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_seasons_value_days`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_seasons_value_days` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `At` bigint DEFAULT NULL,
  `Day` int DEFAULT NULL,
  `CountryWarPublicInfo_Seasons_Value_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Seasons_Value_Id` (`CountryWarPublicInfo_Seasons_Value_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=24783 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_seasons_value_days`
--

LOCK TABLES `countrywarpublicinfo_seasons_value_days` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_days` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo_seasons_value_days` VALUES (13613,0,1795703400,20261126,3316),(13614,1,1795789800,20261127,3316),(13617,0,1796135400,20261201,3318),(13618,1,1796221800,20261202,3318),(13619,2,1796308200,20261203,3318),(13620,3,1796394600,20261204,3318),(13621,4,1796481000,20261205,3318),(13622,5,1796567400,20261206,3318),(13623,6,1796653800,20261207,3318),(13624,7,1796740200,20261208,3318),(13633,0,1797604200,20261218,3320),(13634,1,1797690600,20261219,3320),(13635,2,1797777000,20261220,3320),(13636,3,1797863400,20261221,3320),(24767,0,1795703400,20261126,5512),(24768,1,1795789800,20261127,5512),(24769,0,1796135400,20261201,5513),(24770,1,1796221800,20261202,5513),(24771,2,1796308200,20261203,5513),(24772,3,1796394600,20261204,5513),(24773,4,1796481000,20261205,5513),(24774,5,1796567400,20261206,5513),(24775,6,1796653800,20261207,5513),(24776,7,1796740200,20261208,5513),(24777,0,1797604200,20261218,5514),(24778,1,1797690600,20261219,5514),(24779,2,1797777000,20261220,5514),(24780,3,1797863400,20261221,5514),(24781,4,1797949800,20261222,5514),(24782,5,1798036200,20261223,5514);
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_days` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_seasons_value_days_camps`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_seasons_value_days_camps`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_seasons_value_days_camps` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `Value` int DEFAULT NULL,
  `CountryWarPublicInfo_Seasons_Value_Days_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Seasons_Value_Days_Id` (`CountryWarPublicInfo_Seasons_Value_Days_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=173475 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_seasons_value_days_camps`
--

LOCK TABLES `countrywarpublicinfo_seasons_value_days_camps` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_days_camps` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo_seasons_value_days_camps` VALUES (95285,0,1,13613),(95286,1,2,13613),(95287,2,3,13613),(95288,3,4,13613),(95289,4,5,13613),(95290,5,6,13613),(95291,6,7,13613),(95292,0,1,13614),(95293,1,2,13614),(95294,2,3,13614),(95295,3,4,13614),(95296,4,5,13614),(95297,5,6,13614),(95298,6,7,13614),(95313,0,1,13617),(95314,1,2,13617),(95315,2,3,13617),(95316,3,4,13617),(95317,4,5,13617),(95318,5,6,13617),(95319,6,7,13617),(95320,0,1,13618),(95321,1,2,13618),(95322,2,3,13618),(95323,3,4,13618),(95324,4,5,13618),(95325,5,6,13618),(95326,6,7,13618),(95327,0,1,13619),(95328,1,2,13619),(95329,2,3,13619),(95330,3,4,13619),(95331,4,5,13619),(95332,5,6,13619),(95333,6,7,13619),(95341,0,1,13620),(95342,1,2,13620),(95343,2,3,13620),(95344,3,4,13620),(95345,4,5,13620),(95346,5,6,13620),(95347,6,7,13620),(95355,0,1,13621),(95356,1,2,13621),(95357,2,3,13621),(95358,3,4,13621),(95359,4,5,13621),(95360,5,6,13621),(95361,6,7,13621),(95369,0,1,13622),(95370,1,2,13622),(95371,2,3,13622),(95372,3,4,13622),(95373,4,5,13622),(95374,5,6,13622),(95375,6,7,13622),(95383,0,1,13623),(95384,1,2,13623),(95385,2,3,13623),(95386,3,4,13623),(95387,4,5,13623),(95388,5,6,13623),(95389,6,7,13623),(95397,0,1,13624),(95398,1,2,13624),(95399,2,3,13624),(95400,3,4,13624),(95401,4,5,13624),(95402,5,6,13624),(95403,6,7,13624),(95425,0,1,13633),(95426,1,2,13633),(95427,2,3,13633),(95428,3,4,13633),(95429,4,5,13633),(95430,5,6,13633),(95431,6,7,13633),(95432,0,1,13634),(95433,1,2,13634),(95434,2,3,13634),(95435,3,4,13634),(95436,4,5,13634),(95437,5,6,13634),(95438,6,7,13634),(95439,0,1,13635),(95440,1,2,13635),(95441,2,3,13635),(95442,3,4,13635),(95443,4,5,13635),(95444,5,6,13635),(95445,6,7,13635),(95453,0,1,13636),(95454,1,2,13636),(95455,2,3,13636),(95456,3,4,13636),(95457,4,5,13636),(95458,5,6,13636),(95459,6,7,13636),(173363,0,1,24767),(173364,1,2,24767),(173365,2,3,24767),(173366,3,4,24767),(173367,4,5,24767),(173368,5,6,24767),(173369,6,7,24767),(173370,0,1,24768),(173371,1,2,24768),(173372,2,3,24768),(173373,3,4,24768),(173374,4,5,24768),(173375,5,6,24768),(173376,6,7,24768),(173377,0,1,24769),(173378,1,2,24769),(173379,2,3,24769),(173380,3,4,24769),(173381,4,5,24769),(173382,5,6,24769),(173383,6,7,24769),(173384,0,1,24770),(173385,1,2,24770),(173386,2,3,24770),(173387,3,4,24770),(173388,4,5,24770),(173389,5,6,24770),(173390,6,7,24770),(173391,0,1,24771),(173392,1,2,24771),(173393,2,3,24771),(173394,3,4,24771),(173395,4,5,24771),(173396,5,6,24771),(173397,6,7,24771),(173398,0,1,24772),(173399,1,2,24772),(173400,2,3,24772),(173401,3,4,24772),(173402,4,5,24772),(173403,5,6,24772),(173404,6,7,24772),(173405,0,1,24773),(173406,1,2,24773),(173407,2,3,24773),(173408,3,4,24773),(173409,4,5,24773),(173410,5,6,24773),(173411,6,7,24773),(173412,0,1,24774),(173413,1,2,24774),(173414,2,3,24774),(173415,3,4,24774),(173416,4,5,24774),(173417,5,6,24774),(173418,6,7,24774),(173419,0,1,24775),(173420,1,2,24775),(173421,2,3,24775),(173422,3,4,24775),(173423,4,5,24775),(173424,5,6,24775),(173425,6,7,24775),(173426,0,1,24776),(173427,1,2,24776),(173428,2,3,24776),(173429,3,4,24776),(173430,4,5,24776),(173431,5,6,24776),(173432,6,7,24776),(173433,0,1,24777),(173434,1,2,24777),(173435,2,3,24777),(173436,3,4,24777),(173437,4,5,24777),(173438,5,6,24777),(173439,6,7,24777),(173440,0,1,24778),(173441,1,2,24778),(173442,2,3,24778),(173443,3,4,24778),(173444,4,5,24778),(173445,5,6,24778),(173446,6,7,24778),(173447,0,1,24779),(173448,1,2,24779),(173449,2,3,24779),(173450,3,4,24779),(173451,4,5,24779),(173452,5,6,24779),(173453,6,7,24779),(173454,0,1,24780),(173455,1,2,24780),(173456,2,3,24780),(173457,3,4,24780),(173458,4,5,24780),(173459,5,6,24780),(173460,6,7,24780),(173461,0,1,24781),(173462,1,2,24781),(173463,2,3,24781),(173464,3,4,24781),(173465,4,5,24781),(173466,5,6,24781),(173467,6,7,24781),(173468,0,1,24782),(173469,1,2,24782),(173470,2,3,24782),(173471,3,4,24782),(173472,4,5,24782),(173473,5,6,24782),(173474,6,7,24782);
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_days_camps` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_seasons_value_days_cities`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_seasons_value_days_cities`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_seasons_value_days_cities` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `EntryKey` int DEFAULT NULL,
  `Value` int DEFAULT NULL,
  `CountryWarPublicInfo_Seasons_Value_Days_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Seasons_Value_Days_Id` (`CountryWarPublicInfo_Seasons_Value_Days_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_seasons_value_days_cities`
--

LOCK TABLES `countrywarpublicinfo_seasons_value_days_cities` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_days_cities` DISABLE KEYS */;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_days_cities` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_seasons_value_days_participants`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_seasons_value_days_participants`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_seasons_value_days_participants` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `AccountId` int DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `Story` int DEFAULT NULL,
  `Camp` int DEFAULT NULL,
  `Power` bigint DEFAULT NULL,
  `DisplayedLevel` int DEFAULT NULL,
  `Position` int DEFAULT NULL,
  `Participated` tinyint(1) DEFAULT NULL,
  `CountryWarPublicInfo_Seasons_Value_Days_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Seasons_Value_Days_Id` (`CountryWarPublicInfo_Seasons_Value_Days_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_seasons_value_days_participants`
--

LOCK TABLES `countrywarpublicinfo_seasons_value_days_participants` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_days_participants` DISABLE KEYS */;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_days_participants` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_seasons_value_days_scores`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_seasons_value_days_scores`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_seasons_value_days_scores` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `EntryKey` int DEFAULT NULL,
  `Value` bigint DEFAULT NULL,
  `CountryWarPublicInfo_Seasons_Value_Days_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Seasons_Value_Days_Id` (`CountryWarPublicInfo_Seasons_Value_Days_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=173475 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_seasons_value_days_scores`
--

LOCK TABLES `countrywarpublicinfo_seasons_value_days_scores` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_days_scores` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo_seasons_value_days_scores` VALUES (95285,0,1,0,13613),(95286,1,2,0,13613),(95287,2,3,0,13613),(95288,3,4,0,13613),(95289,4,5,0,13613),(95290,5,6,0,13613),(95291,6,7,0,13613),(95292,0,1,0,13614),(95293,1,2,0,13614),(95294,2,3,0,13614),(95295,3,4,0,13614),(95296,4,5,0,13614),(95297,5,6,0,13614),(95298,6,7,0,13614),(95313,0,1,0,13617),(95314,1,2,0,13617),(95315,2,3,0,13617),(95316,3,4,0,13617),(95317,4,5,0,13617),(95318,5,6,0,13617),(95319,6,7,0,13617),(95320,0,1,0,13618),(95321,1,2,0,13618),(95322,2,3,0,13618),(95323,3,4,0,13618),(95324,4,5,0,13618),(95325,5,6,0,13618),(95326,6,7,0,13618),(95327,0,1,0,13619),(95328,1,2,0,13619),(95329,2,3,0,13619),(95330,3,4,0,13619),(95331,4,5,0,13619),(95332,5,6,0,13619),(95333,6,7,0,13619),(95341,0,1,0,13620),(95342,1,2,0,13620),(95343,2,3,0,13620),(95344,3,4,0,13620),(95345,4,5,0,13620),(95346,5,6,0,13620),(95347,6,7,0,13620),(95355,0,1,0,13621),(95356,1,2,0,13621),(95357,2,3,0,13621),(95358,3,4,0,13621),(95359,4,5,0,13621),(95360,5,6,0,13621),(95361,6,7,0,13621),(95369,0,1,0,13622),(95370,1,2,0,13622),(95371,2,3,0,13622),(95372,3,4,0,13622),(95373,4,5,0,13622),(95374,5,6,0,13622),(95375,6,7,0,13622),(95383,0,1,0,13623),(95384,1,2,0,13623),(95385,2,3,0,13623),(95386,3,4,0,13623),(95387,4,5,0,13623),(95388,5,6,0,13623),(95389,6,7,0,13623),(95397,0,1,0,13624),(95398,1,2,0,13624),(95399,2,3,0,13624),(95400,3,4,0,13624),(95401,4,5,0,13624),(95402,5,6,0,13624),(95403,6,7,0,13624),(95425,0,1,0,13633),(95426,1,2,0,13633),(95427,2,3,0,13633),(95428,3,4,0,13633),(95429,4,5,0,13633),(95430,5,6,0,13633),(95431,6,7,0,13633),(95432,0,1,0,13634),(95433,1,2,0,13634),(95434,2,3,0,13634),(95435,3,4,0,13634),(95436,4,5,0,13634),(95437,5,6,0,13634),(95438,6,7,0,13634),(95439,0,1,0,13635),(95440,1,2,0,13635),(95441,2,3,0,13635),(95442,3,4,0,13635),(95443,4,5,0,13635),(95444,5,6,0,13635),(95445,6,7,0,13635),(95453,0,1,0,13636),(95454,1,2,0,13636),(95455,2,3,0,13636),(95456,3,4,0,13636),(95457,4,5,0,13636),(95458,5,6,0,13636),(95459,6,7,0,13636),(173363,0,1,0,24767),(173364,1,2,0,24767),(173365,2,3,0,24767),(173366,3,4,0,24767),(173367,4,5,0,24767),(173368,5,6,0,24767),(173369,6,7,0,24767),(173370,0,1,0,24768),(173371,1,2,0,24768),(173372,2,3,0,24768),(173373,3,4,0,24768),(173374,4,5,0,24768),(173375,5,6,0,24768),(173376,6,7,0,24768),(173377,0,1,0,24769),(173378,1,2,0,24769),(173379,2,3,0,24769),(173380,3,4,0,24769),(173381,4,5,0,24769),(173382,5,6,0,24769),(173383,6,7,0,24769),(173384,0,1,0,24770),(173385,1,2,0,24770),(173386,2,3,0,24770),(173387,3,4,0,24770),(173388,4,5,0,24770),(173389,5,6,0,24770),(173390,6,7,0,24770),(173391,0,1,0,24771),(173392,1,2,0,24771),(173393,2,3,0,24771),(173394,3,4,0,24771),(173395,4,5,0,24771),(173396,5,6,0,24771),(173397,6,7,0,24771),(173398,0,1,0,24772),(173399,1,2,0,24772),(173400,2,3,0,24772),(173401,3,4,0,24772),(173402,4,5,0,24772),(173403,5,6,0,24772),(173404,6,7,0,24772),(173405,0,1,0,24773),(173406,1,2,0,24773),(173407,2,3,0,24773),(173408,3,4,0,24773),(173409,4,5,0,24773),(173410,5,6,0,24773),(173411,6,7,0,24773),(173412,0,1,0,24774),(173413,1,2,0,24774),(173414,2,3,0,24774),(173415,3,4,0,24774),(173416,4,5,0,24774),(173417,5,6,0,24774),(173418,6,7,0,24774),(173419,0,1,0,24775),(173420,1,2,0,24775),(173421,2,3,0,24775),(173422,3,4,0,24775),(173423,4,5,0,24775),(173424,5,6,0,24775),(173425,6,7,0,24775),(173426,0,1,0,24776),(173427,1,2,0,24776),(173428,2,3,0,24776),(173429,3,4,0,24776),(173430,4,5,0,24776),(173431,5,6,0,24776),(173432,6,7,0,24776),(173433,0,1,0,24777),(173434,1,2,0,24777),(173435,2,3,0,24777),(173436,3,4,0,24777),(173437,4,5,0,24777),(173438,5,6,0,24777),(173439,6,7,0,24777),(173440,0,1,0,24778),(173441,1,2,0,24778),(173442,2,3,0,24778),(173443,3,4,0,24778),(173444,4,5,0,24778),(173445,5,6,0,24778),(173446,6,7,0,24778),(173447,0,1,0,24779),(173448,1,2,0,24779),(173449,2,3,0,24779),(173450,3,4,0,24779),(173451,4,5,0,24779),(173452,5,6,0,24779),(173453,6,7,0,24779),(173454,0,1,0,24780),(173455,1,2,0,24780),(173456,2,3,0,24780),(173457,3,4,0,24780),(173458,4,5,0,24780),(173459,5,6,0,24780),(173460,6,7,0,24780),(173461,0,1,0,24781),(173462,1,2,0,24781),(173463,2,3,0,24781),(173464,3,4,0,24781),(173465,4,5,0,24781),(173466,5,6,0,24781),(173467,6,7,0,24781),(173468,0,1,0,24782),(173469,1,2,0,24782),(173470,2,3,0,24782),(173471,3,4,0,24782),(173472,4,5,0,24782),(173473,5,6,0,24782),(173474,6,7,0,24782);
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_days_scores` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_seasons_value_final`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_seasons_value_final`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_seasons_value_final` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `At` bigint DEFAULT NULL,
  `Day` int DEFAULT NULL,
  `CountryWarPublicInfo_Seasons_Value_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Seasons_Value_Id` (`CountryWarPublicInfo_Seasons_Value_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=3677 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_seasons_value_final`
--

LOCK TABLES `countrywarpublicinfo_seasons_value_final` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_final` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo_seasons_value_final` VALUES (2211,0,1795789800,20261127,3316),(2213,0,1796740200,20261208,3318),(3675,0,1795789800,20261127,5512),(3676,0,1796740200,20261208,5513);
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_final` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_seasons_value_final_camps`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_seasons_value_final_camps`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_seasons_value_final_camps` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `Value` int DEFAULT NULL,
  `CountryWarPublicInfo_Seasons_Value_Final_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Seasons_Value_Final_Id` (`CountryWarPublicInfo_Seasons_Value_Final_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=25733 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_seasons_value_final_camps`
--

LOCK TABLES `countrywarpublicinfo_seasons_value_final_camps` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_final_camps` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo_seasons_value_final_camps` VALUES (15471,0,1,2211),(15472,1,2,2211),(15473,2,3,2211),(15474,3,4,2211),(15475,4,5,2211),(15476,5,6,2211),(15477,6,7,2211),(15485,0,1,2213),(15486,1,2,2213),(15487,2,3,2213),(15488,3,4,2213),(15489,4,5,2213),(15490,5,6,2213),(15491,6,7,2213),(25719,0,1,3675),(25720,1,2,3675),(25721,2,3,3675),(25722,3,4,3675),(25723,4,5,3675),(25724,5,6,3675),(25725,6,7,3675),(25726,0,1,3676),(25727,1,2,3676),(25728,2,3,3676),(25729,3,4,3676),(25730,4,5,3676),(25731,5,6,3676),(25732,6,7,3676);
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_final_camps` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_seasons_value_final_cities`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_seasons_value_final_cities`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_seasons_value_final_cities` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `EntryKey` int DEFAULT NULL,
  `Value` int DEFAULT NULL,
  `CountryWarPublicInfo_Seasons_Value_Final_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Seasons_Value_Final_Id` (`CountryWarPublicInfo_Seasons_Value_Final_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_seasons_value_final_cities`
--

LOCK TABLES `countrywarpublicinfo_seasons_value_final_cities` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_final_cities` DISABLE KEYS */;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_final_cities` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_seasons_value_final_participants`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_seasons_value_final_participants`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_seasons_value_final_participants` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `AccountId` int DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `Story` int DEFAULT NULL,
  `Camp` int DEFAULT NULL,
  `Power` bigint DEFAULT NULL,
  `DisplayedLevel` int DEFAULT NULL,
  `Position` int DEFAULT NULL,
  `Participated` tinyint(1) DEFAULT NULL,
  `CountryWarPublicInfo_Seasons_Value_Final_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Seasons_Value_Final_Id` (`CountryWarPublicInfo_Seasons_Value_Final_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_seasons_value_final_participants`
--

LOCK TABLES `countrywarpublicinfo_seasons_value_final_participants` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_final_participants` DISABLE KEYS */;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_final_participants` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_seasons_value_final_scores`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_seasons_value_final_scores`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_seasons_value_final_scores` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `EntryKey` int DEFAULT NULL,
  `Value` bigint DEFAULT NULL,
  `CountryWarPublicInfo_Seasons_Value_Final_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Seasons_Value_Final_Id` (`CountryWarPublicInfo_Seasons_Value_Final_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=25733 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_seasons_value_final_scores`
--

LOCK TABLES `countrywarpublicinfo_seasons_value_final_scores` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_final_scores` DISABLE KEYS */;
INSERT INTO `countrywarpublicinfo_seasons_value_final_scores` VALUES (15471,0,1,0,2211),(15472,1,2,0,2211),(15473,2,3,0,2211),(15474,3,4,0,2211),(15475,4,5,0,2211),(15476,5,6,0,2211),(15477,6,7,0,2211),(15485,0,1,0,2213),(15486,1,2,0,2213),(15487,2,3,0,2213),(15488,3,4,0,2213),(15489,4,5,0,2213),(15490,5,6,0,2213),(15491,6,7,0,2213),(25719,0,1,0,3675),(25720,1,2,0,3675),(25721,2,3,0,3675),(25722,3,4,0,3675),(25723,4,5,0,3675),(25724,5,6,0,3675),(25725,6,7,0,3675),(25726,0,1,0,3676),(25727,1,2,0,3676),(25728,2,3,0,3676),(25729,3,4,0,3676),(25730,4,5,0,3676),(25731,5,6,0,3676),(25732,6,7,0,3676);
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_final_scores` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `countrywarpublicinfo_seasons_value_positions`
--

DROP TABLE IF EXISTS `countrywarpublicinfo_seasons_value_positions`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `countrywarpublicinfo_seasons_value_positions` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `EntryKey` bigint DEFAULT NULL,
  `Value` int DEFAULT NULL,
  `CountryWarPublicInfo_Seasons_Value_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `CountryWarPublicInfo_Seasons_Value_Id` (`CountryWarPublicInfo_Seasons_Value_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `countrywarpublicinfo_seasons_value_positions`
--

LOCK TABLES `countrywarpublicinfo_seasons_value_positions` WRITE;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_positions` DISABLE KEYS */;
/*!40000 ALTER TABLE `countrywarpublicinfo_seasons_value_positions` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `firstachievementpublicinfo`
--

DROP TABLE IF EXISTS `firstachievementpublicinfo`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `firstachievementpublicinfo` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ServerId` int DEFAULT NULL,
  `CommitKey` varchar(255) DEFAULT NULL,
  PRIMARY KEY (`Id`)
) ENGINE=InnoDB AUTO_INCREMENT=34 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `firstachievementpublicinfo`
--

LOCK TABLES `firstachievementpublicinfo` WRITE;
/*!40000 ALTER TABLE `firstachievementpublicinfo` DISABLE KEYS */;
INSERT INTO `firstachievementpublicinfo` VALUES (33,1,'ca07956d65704dcfa302f76dd5728148');
/*!40000 ALTER TABLE `firstachievementpublicinfo` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `firstachievementpublicinfo_pending`
--

DROP TABLE IF EXISTS `firstachievementpublicinfo_pending`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `firstachievementpublicinfo_pending` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `OperationKey` varchar(255) DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `FirstAchievementPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `FirstAchievementPublicInfo_Id` (`FirstAchievementPublicInfo_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=17 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `firstachievementpublicinfo_pending`
--

LOCK TABLES `firstachievementpublicinfo_pending` WRITE;
/*!40000 ALTER TABLE `firstachievementpublicinfo_pending` DISABLE KEYS */;
/*!40000 ALTER TABLE `firstachievementpublicinfo_pending` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `firstachievementpublicinfo_pending_changes`
--

DROP TABLE IF EXISTS `firstachievementpublicinfo_pending_changes`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `firstachievementpublicinfo_pending_changes` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ActivityId` int DEFAULT NULL,
  `ObjectId` int DEFAULT NULL,
  `Type` int DEFAULT NULL,
  `System` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `Claimed` tinyint(1) DEFAULT NULL,
  `FirstAchievementPublicInfo_Pending_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `FirstAchievementPublicInfo_Pending_Id` (`FirstAchievementPublicInfo_Pending_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=17 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `firstachievementpublicinfo_pending_changes`
--

LOCK TABLES `firstachievementpublicinfo_pending_changes` WRITE;
/*!40000 ALTER TABLE `firstachievementpublicinfo_pending_changes` DISABLE KEYS */;
/*!40000 ALTER TABLE `firstachievementpublicinfo_pending_changes` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `firstachievementpublicinfo_winners`
--

DROP TABLE IF EXISTS `firstachievementpublicinfo_winners`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `firstachievementpublicinfo_winners` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ActivityId` int DEFAULT NULL,
  `ObjectId` int DEFAULT NULL,
  `Type` int DEFAULT NULL,
  `System` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `Claimed` tinyint(1) DEFAULT NULL,
  `FirstAchievementPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `FirstAchievementPublicInfo_Id` (`FirstAchievementPublicInfo_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=257 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `firstachievementpublicinfo_winners`
--

LOCK TABLES `firstachievementpublicinfo_winners` WRITE;
/*!40000 ALTER TABLE `firstachievementpublicinfo_winners` DISABLE KEYS */;
INSERT INTO `firstachievementpublicinfo_winners` VALUES (241,75,1000401,2,1,1,'?????185',0,33),(242,75,1000541,2,1,1,'?????185',0,33),(243,75,1000553,2,1,1,'?????185',0,33),(244,75,1000542,2,1,1,'?????185',0,33),(245,75,1000556,2,1,1,'?????185',0,33),(246,75,204011,2,1,1,'?????185',0,33),(247,77,283101,1,1,1,'?????185',0,33),(248,77,130113,1,1,1,'?????185',0,33),(249,75,1000761,2,1,1,'?????185',0,33),(250,75,1000762,2,1,1,'?????185',0,33),(251,75,1000776,2,1,1,'?????185',0,33),(252,77,282101,1,1,1,'?????185',0,33),(253,77,282103,1,1,1,'?????185',0,33),(254,77,282102,1,1,1,'?????185',0,33),(255,77,282105,1,1,1,'?????185',0,33),(256,77,282104,1,1,1,'?????185',0,33);
/*!40000 ALTER TABLE `firstachievementpublicinfo_winners` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `flippingfunpublicinfo`
--

DROP TABLE IF EXISTS `flippingfunpublicinfo`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `flippingfunpublicinfo` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ServerId` int DEFAULT NULL,
  `CommitKey` varchar(255) DEFAULT NULL,
  PRIMARY KEY (`Id`)
) ENGINE=InnoDB AUTO_INCREMENT=2 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `flippingfunpublicinfo`
--

LOCK TABLES `flippingfunpublicinfo` WRITE;
/*!40000 ALTER TABLE `flippingfunpublicinfo` DISABLE KEYS */;
INSERT INTO `flippingfunpublicinfo` VALUES (1,1,'949f3deda61a4c66a1721b90b640c846');
/*!40000 ALTER TABLE `flippingfunpublicinfo` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `flippingfunpublicinfo_pending`
--

DROP TABLE IF EXISTS `flippingfunpublicinfo_pending`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `flippingfunpublicinfo_pending` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` bigint DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `Round` bigint DEFAULT NULL,
  `At` int DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `OperationKey` varchar(255) DEFAULT NULL,
  `FlippingFunPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `FlippingFunPublicInfo_Id` (`FlippingFunPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `flippingfunpublicinfo_pending`
--

LOCK TABLES `flippingfunpublicinfo_pending` WRITE;
/*!40000 ALTER TABLE `flippingfunpublicinfo_pending` DISABLE KEYS */;
/*!40000 ALTER TABLE `flippingfunpublicinfo_pending` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `flippingfunpublicinfo_records`
--

DROP TABLE IF EXISTS `flippingfunpublicinfo_records`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `flippingfunpublicinfo_records` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` bigint DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `Round` bigint DEFAULT NULL,
  `At` int DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `OperationKey` varchar(255) DEFAULT NULL,
  `FlippingFunPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `FlippingFunPublicInfo_Id` (`FlippingFunPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `flippingfunpublicinfo_records`
--

LOCK TABLES `flippingfunpublicinfo_records` WRITE;
/*!40000 ALTER TABLE `flippingfunpublicinfo_records` DISABLE KEYS */;
/*!40000 ALTER TABLE `flippingfunpublicinfo_records` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `guildpublicinfo`
--

DROP TABLE IF EXISTS `guildpublicinfo`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `guildpublicinfo` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ServerId` int DEFAULT NULL,
  `CommitKey` varchar(255) DEFAULT NULL,
  PRIMARY KEY (`Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `guildpublicinfo`
--

LOCK TABLES `guildpublicinfo` WRITE;
/*!40000 ALTER TABLE `guildpublicinfo` DISABLE KEYS */;
/*!40000 ALTER TABLE `guildpublicinfo` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `guildpublicinfo_applies`
--

DROP TABLE IF EXISTS `guildpublicinfo_applies`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `guildpublicinfo_applies` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `GuildId` bigint DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `AccountId` int DEFAULT NULL,
  `Attack` double DEFAULT NULL,
  `VipLevel` int DEFAULT NULL,
  `Job` int DEFAULT NULL,
  `Sex` int DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `ApplyTime` int DEFAULT NULL,
  `Lv` int DEFAULT NULL,
  `ZsLevel` int DEFAULT NULL,
  `LocationFbId` int DEFAULT NULL,
  `JobInherit` int DEFAULT NULL,
  `AscensionLv` int DEFAULT NULL,
  `GuildPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `GuildPublicInfo_Id` (`GuildPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `guildpublicinfo_applies`
--

LOCK TABLES `guildpublicinfo_applies` WRITE;
/*!40000 ALTER TABLE `guildpublicinfo_applies` DISABLE KEYS */;
/*!40000 ALTER TABLE `guildpublicinfo_applies` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `guildpublicinfo_guilds`
--

DROP TABLE IF EXISTS `guildpublicinfo_guilds`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `guildpublicinfo_guilds` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `GuildId` bigint DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `HallLevel` int DEFAULT NULL,
  `StudyLevel` int DEFAULT NULL,
  `ShopLevel` int DEFAULT NULL,
  `CommentLevel` int DEFAULT NULL,
  `Money` int DEFAULT NULL,
  `Notice` varchar(255) DEFAULT NULL,
  `IsAuto` int DEFAULT NULL,
  `AttrLimit` int DEFAULT NULL,
  `FireLvl` int DEFAULT NULL,
  `FireVal` int DEFAULT NULL,
  `ChangeNameNum` int DEFAULT NULL,
  `FlagState` int DEFAULT NULL,
  `FlagIndex` int DEFAULT NULL,
  `ColorIndex` int DEFAULT NULL,
  `LogoIndex` int DEFAULT NULL,
  `PresidentActorId` bigint DEFAULT NULL,
  `CreateTime` int DEFAULT NULL,
  `GuildPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `GuildPublicInfo_Id` (`GuildPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `guildpublicinfo_guilds`
--

LOCK TABLES `guildpublicinfo_guilds` WRITE;
/*!40000 ALTER TABLE `guildpublicinfo_guilds` DISABLE KEYS */;
/*!40000 ALTER TABLE `guildpublicinfo_guilds` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `guildpublicinfo_members`
--

DROP TABLE IF EXISTS `guildpublicinfo_members`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `guildpublicinfo_members` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `GuildId` bigint DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `AccountId` int DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `Power` double DEFAULT NULL,
  `Office` int DEFAULT NULL,
  `Job` int DEFAULT NULL,
  `Sex` int DEFAULT NULL,
  `VipLevel` int DEFAULT NULL,
  `MonthCard` int DEFAULT NULL,
  `Contribution` int DEFAULT NULL,
  `CurContribution` int DEFAULT NULL,
  `SevenContribution` int DEFAULT NULL,
  `DownTime` int DEFAULT NULL,
  `Lv` int DEFAULT NULL,
  `ZsLevel` int DEFAULT NULL,
  `LocationFbId` int DEFAULT NULL,
  `JobInherit` int DEFAULT NULL,
  `AscensionLv` int DEFAULT NULL,
  `JoinedAt` int DEFAULT NULL,
  `GuildPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `GuildPublicInfo_Id` (`GuildPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `guildpublicinfo_members`
--

LOCK TABLES `guildpublicinfo_members` WRITE;
/*!40000 ALTER TABLE `guildpublicinfo_members` DISABLE KEYS */;
/*!40000 ALTER TABLE `guildpublicinfo_members` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `guildpublicinfo_skills`
--

DROP TABLE IF EXISTS `guildpublicinfo_skills`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `guildpublicinfo_skills` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `GuildId` bigint DEFAULT NULL,
  `Index` int DEFAULT NULL,
  `Level` int DEFAULT NULL,
  `GuildPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `GuildPublicInfo_Id` (`GuildPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `guildpublicinfo_skills`
--

LOCK TABLES `guildpublicinfo_skills` WRITE;
/*!40000 ALTER TABLE `guildpublicinfo_skills` DISABLE KEYS */;
/*!40000 ALTER TABLE `guildpublicinfo_skills` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `guildpublicinfo_warehouseattrs`
--

DROP TABLE IF EXISTS `guildpublicinfo_warehouseattrs`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `guildpublicinfo_warehouseattrs` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `GuildId` bigint DEFAULT NULL,
  `Handle` bigint DEFAULT NULL,
  `AttrKey` int DEFAULT NULL,
  `AttrValue` double DEFAULT NULL,
  `GuildPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `GuildPublicInfo_Id` (`GuildPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `guildpublicinfo_warehouseattrs`
--

LOCK TABLES `guildpublicinfo_warehouseattrs` WRITE;
/*!40000 ALTER TABLE `guildpublicinfo_warehouseattrs` DISABLE KEYS */;
/*!40000 ALTER TABLE `guildpublicinfo_warehouseattrs` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `guildpublicinfo_warehouseitems`
--

DROP TABLE IF EXISTS `guildpublicinfo_warehouseitems`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `guildpublicinfo_warehouseitems` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `GuildId` bigint DEFAULT NULL,
  `Handle` bigint DEFAULT NULL,
  `ItemId` int DEFAULT NULL,
  `Count` int DEFAULT NULL,
  `Bind` tinyint(1) DEFAULT NULL,
  `CountryWarSeason` int DEFAULT NULL,
  `WhiteStar` int DEFAULT NULL,
  `GoldStar` int DEFAULT NULL,
  `SupId` int DEFAULT NULL,
  `Insured` tinyint(1) DEFAULT NULL,
  `AutoInsure` tinyint(1) DEFAULT NULL,
  `InsureFlag` tinyint(1) DEFAULT NULL,
  `DepositedByActorId` bigint DEFAULT NULL,
  `DepositedAt` int DEFAULT NULL,
  `GuildPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `GuildPublicInfo_Id` (`GuildPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `guildpublicinfo_warehouseitems`
--

LOCK TABLES `guildpublicinfo_warehouseitems` WRITE;
/*!40000 ALTER TABLE `guildpublicinfo_warehouseitems` DISABLE KEYS */;
/*!40000 ALTER TABLE `guildpublicinfo_warehouseitems` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `guildpublicinfo_warehouserecords`
--

DROP TABLE IF EXISTS `guildpublicinfo_warehouserecords`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `guildpublicinfo_warehouserecords` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `GuildId` bigint DEFAULT NULL,
  `OptType` int DEFAULT NULL,
  `ItemId` int DEFAULT NULL,
  `Time` double DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `Count` int DEFAULT NULL,
  `GuildPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `GuildPublicInfo_Id` (`GuildPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `guildpublicinfo_warehouserecords`
--

LOCK TABLES `guildpublicinfo_warehouserecords` WRITE;
/*!40000 ALTER TABLE `guildpublicinfo_warehouserecords` DISABLE KEYS */;
/*!40000 ALTER TABLE `guildpublicinfo_warehouserecords` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo`
--

DROP TABLE IF EXISTS `imperiumpublicinfo`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ServerId` int DEFAULT NULL,
  `CommitKey` varchar(255) DEFAULT NULL,
  PRIMARY KEY (`Id`)
) ENGINE=InnoDB AUTO_INCREMENT=3 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo`
--

LOCK TABLES `imperiumpublicinfo` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo` DISABLE KEYS */;
INSERT INTO `imperiumpublicinfo` VALUES (2,1,'bd70ee1c7eed434c8d22e90ccf70344d');
/*!40000 ALTER TABLE `imperiumpublicinfo` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_allianceapplies`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_allianceapplies`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_allianceapplies` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `ApplicantCampId` int DEFAULT NULL,
  `TargetCampId` int DEFAULT NULL,
  `CreatedAt` int DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_allianceapplies`
--

LOCK TABLES `imperiumpublicinfo_allianceapplies` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_allianceapplies` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_allianceapplies` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_alliances`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_alliances`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_alliances` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `OverlordCampId` int DEFAULT NULL,
  `VassalCampId` int DEFAULT NULL,
  `AllianceCode` int DEFAULT NULL,
  `CreatedAt` int DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_alliances`
--

LOCK TABLES `imperiumpublicinfo_alliances` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_alliances` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_alliances` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_attackers`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_attackers`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_attackers` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `NodeId` int DEFAULT NULL,
  `CampId` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `AttackValue` int DEFAULT NULL,
  `UpdatedAt` int DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_attackers`
--

LOCK TABLES `imperiumpublicinfo_attackers` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_attackers` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_attackers` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_breaks`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_breaks`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_breaks` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `NodeId` int DEFAULT NULL,
  `CampId` int DEFAULT NULL,
  `Role` int DEFAULT NULL,
  `StartAt` int DEFAULT NULL,
  `DisconnectTime` int DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_breaks`
--

LOCK TABLES `imperiumpublicinfo_breaks` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_breaks` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_breaks` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_cities`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_cities`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_cities` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `NodeId` int DEFAULT NULL,
  `OwnerCampId` int DEFAULT NULL,
  `OccupyTime` int DEFAULT NULL,
  `BelongAddTime` int DEFAULT NULL,
  `UpdatedAt` int DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_cities`
--

LOCK TABLES `imperiumpublicinfo_cities` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_cities` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_cities` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_dailycities`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_dailycities`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_dailycities` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `DayStamp` int DEFAULT NULL,
  `NodeId` int DEFAULT NULL,
  `OwnerCampId` int DEFAULT NULL,
  `DefenderActorId` bigint DEFAULT NULL,
  `DefenderName` varchar(255) DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_dailycities`
--

LOCK TABLES `imperiumpublicinfo_dailycities` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_dailycities` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_dailycities` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_defenders`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_defenders`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_defenders` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `NodeId` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `ServerId` int DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `Job` int DEFAULT NULL,
  `Sex` int DEFAULT NULL,
  `Hp` double DEFAULT NULL,
  `AppointedAt` int DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_defenders`
--

LOCK TABLES `imperiumpublicinfo_defenders` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_defenders` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_defenders` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_dispatches`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_dispatches`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_dispatches` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `OperationKey` varchar(255) DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `SeasonId` int DEFAULT NULL,
  `NodeId` int DEFAULT NULL,
  `CampId` int DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `Troops` int DEFAULT NULL,
  `DispatchTimes` int DEFAULT NULL,
  `MoralePct` int DEFAULT NULL,
  `CreatedAt` int DEFAULT NULL,
  `EndTime` int DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_dispatches`
--

LOCK TABLES `imperiumpublicinfo_dispatches` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_dispatches` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_dispatches` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_finalpersonalrewards`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_finalpersonalrewards`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_finalpersonalrewards` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `CampId` int DEFAULT NULL,
  `Rewards` varchar(255) DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_finalpersonalrewards`
--

LOCK TABLES `imperiumpublicinfo_finalpersonalrewards` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_finalpersonalrewards` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_finalpersonalrewards` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_finalrankrewards`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_finalrankrewards`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_finalrankrewards` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `CampId` int DEFAULT NULL,
  `Rank` int DEFAULT NULL,
  `Troops` int DEFAULT NULL,
  `TierId` int DEFAULT NULL,
  `Rewards` varchar(255) DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_finalrankrewards`
--

LOCK TABLES `imperiumpublicinfo_finalrankrewards` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_finalrankrewards` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_finalrankrewards` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_finalrewards`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_finalrewards`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_finalrewards` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `CampId` int DEFAULT NULL,
  `AllianceCode` int DEFAULT NULL,
  `CityCount` int DEFAULT NULL,
  `Rewards` varchar(255) DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_finalrewards`
--

LOCK TABLES `imperiumpublicinfo_finalrewards` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_finalrewards` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_finalrewards` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_finalsettles`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_finalsettles`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_finalsettles` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `SettledAt` int DEFAULT NULL,
  `WinnerCities` int DEFAULT NULL,
  `RewardActors` int DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=3 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_finalsettles`
--

LOCK TABLES `imperiumpublicinfo_finalsettles` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_finalsettles` DISABLE KEYS */;
INSERT INTO `imperiumpublicinfo_finalsettles` VALUES (1,1,1797963636,0,0,2),(2,2,1797963636,0,0,2);
/*!40000 ALTER TABLE `imperiumpublicinfo_finalsettles` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_finalultimaterewards`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_finalultimaterewards`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_finalultimaterewards` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `CampId` int DEFAULT NULL,
  `AllianceCode` int DEFAULT NULL,
  `GoalCities` int DEFAULT NULL,
  `Rewards` varchar(255) DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_finalultimaterewards`
--

LOCK TABLES `imperiumpublicinfo_finalultimaterewards` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_finalultimaterewards` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_finalultimaterewards` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_history`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_history`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_history` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `NodeId` int DEFAULT NULL,
  `CampId` int DEFAULT NULL,
  `CampName` varchar(255) DEFAULT NULL,
  `OccupyTime` int DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_history`
--

LOCK TABLES `imperiumpublicinfo_history` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_history` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_history` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_kingsettles`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_kingsettles`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_kingsettles` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `NodeId` int DEFAULT NULL,
  `SettledDay` int DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_kingsettles`
--

LOCK TABLES `imperiumpublicinfo_kingsettles` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_kingsettles` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_kingsettles` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_pending`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_pending`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_pending` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `OperationKey` varchar(255) DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `SeasonId` int DEFAULT NULL,
  `NodeId` int DEFAULT NULL,
  `CampId` int DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `Troops` int DEFAULT NULL,
  `DispatchTimes` int DEFAULT NULL,
  `MoralePct` int DEFAULT NULL,
  `CreatedAt` int DEFAULT NULL,
  `EndTime` int DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_pending`
--

LOCK TABLES `imperiumpublicinfo_pending` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_pending` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_pending` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_settled`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_settled`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_settled` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `OperationKey` varchar(255) DEFAULT NULL,
  `NodeId` int DEFAULT NULL,
  `CampId` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `AttackValue` int DEFAULT NULL,
  `SettledAt` int DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_settled`
--

LOCK TABLES `imperiumpublicinfo_settled` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_settled` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_settled` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `imperiumpublicinfo_zonelogs`
--

DROP TABLE IF EXISTS `imperiumpublicinfo_zonelogs`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `imperiumpublicinfo_zonelogs` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SeasonId` int DEFAULT NULL,
  `LogType` int DEFAULT NULL,
  `LogTime` int DEFAULT NULL,
  `Seq` int DEFAULT NULL,
  `Params` varchar(255) DEFAULT NULL,
  `ImperiumPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `ImperiumPublicInfo_Id` (`ImperiumPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `imperiumpublicinfo_zonelogs`
--

LOCK TABLES `imperiumpublicinfo_zonelogs` WRITE;
/*!40000 ALTER TABLE `imperiumpublicinfo_zonelogs` DISABLE KEYS */;
/*!40000 ALTER TABLE `imperiumpublicinfo_zonelogs` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `localaccount`
--

DROP TABLE IF EXISTS `localaccount`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `localaccount` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `AccountKey` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci DEFAULT NULL,
  `PasswordSalt` blob,
  `PasswordHash` blob,
  `PasswordIterations` int DEFAULT NULL,
  `CreatedAt` bigint DEFAULT NULL,
  `LastLoginAt` bigint DEFAULT NULL,
  PRIMARY KEY (`Id`),
  UNIQUE KEY `UX_LocalAccount_Key` (`AccountKey`)
) ENGINE=InnoDB AUTO_INCREMENT=8 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `localaccount`
--

LOCK TABLES `localaccount` WRITE;
/*!40000 ALTER TABLE `localaccount` DISABLE KEYS */;
INSERT INTO `localaccount` VALUES (1,'testuser01',0x235EDF19679635D2C92C47230FA61F1A,0x0CE8DA82CE5724C5D3F3B673FED9D7990D392175074F8A3BBAA3DA41826BD9DD,120000,1797503977,1798077325),(3,'3820568',0x8C2C877B2DE17FED160CE91887BD1009,0x1B277CBE9A7766D037DFCEA8E9A722D699FABBA03DA6CAC0C938FAAD54CDFB98,120000,1797556591,1797556591),(4,'testuser02',0xD61FCCF202E36FA35F183977463DB716,0xFE5565182A3B69101243E692354F49AB3C9A9E26E3A61A029BD3F828251AB19F,120000,1797557067,1798075556),(6,'testuser03',0xD088BD65A3CE5BDF0C5A8B4CAEE26720,0x79E0461711AE3EA4535F48A927C82FE0B8B141B2D6B2C22E516234FD698EC9A3,120000,1797558813,1797560178);
/*!40000 ALTER TABLE `localaccount` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `mainlandpublicinfo`
--

DROP TABLE IF EXISTS `mainlandpublicinfo`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `mainlandpublicinfo` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ServerId` int DEFAULT NULL,
  `CommitKey` varchar(255) DEFAULT NULL,
  PRIMARY KEY (`Id`)
) ENGINE=InnoDB AUTO_INCREMENT=2 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `mainlandpublicinfo`
--

LOCK TABLES `mainlandpublicinfo` WRITE;
/*!40000 ALTER TABLE `mainlandpublicinfo` DISABLE KEYS */;
INSERT INTO `mainlandpublicinfo` VALUES (1,1,'4b06350e5a9c4ed5aec13000606f8f59');
/*!40000 ALTER TABLE `mainlandpublicinfo` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `mainlandpublicinfo_contributions`
--

DROP TABLE IF EXISTS `mainlandpublicinfo_contributions`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `mainlandpublicinfo_contributions` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `PillarId` int DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `Count` int DEFAULT NULL,
  `MainlandPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MainlandPublicInfo_Id` (`MainlandPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `mainlandpublicinfo_contributions`
--

LOCK TABLES `mainlandpublicinfo_contributions` WRITE;
/*!40000 ALTER TABLE `mainlandpublicinfo_contributions` DISABLE KEYS */;
/*!40000 ALTER TABLE `mainlandpublicinfo_contributions` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `mainlandpublicinfo_enteredactors`
--

DROP TABLE IF EXISTS `mainlandpublicinfo_enteredactors`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `mainlandpublicinfo_enteredactors` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `MainlandPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MainlandPublicInfo_Id` (`MainlandPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `mainlandpublicinfo_enteredactors`
--

LOCK TABLES `mainlandpublicinfo_enteredactors` WRITE;
/*!40000 ALTER TABLE `mainlandpublicinfo_enteredactors` DISABLE KEYS */;
/*!40000 ALTER TABLE `mainlandpublicinfo_enteredactors` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `mainlandpublicinfo_pending`
--

DROP TABLE IF EXISTS `mainlandpublicinfo_pending`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `mainlandpublicinfo_pending` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `PillarId` int DEFAULT NULL,
  `Count` int DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `OperationKey` varchar(255) DEFAULT NULL,
  `MainlandPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MainlandPublicInfo_Id` (`MainlandPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `mainlandpublicinfo_pending`
--

LOCK TABLES `mainlandpublicinfo_pending` WRITE;
/*!40000 ALTER TABLE `mainlandpublicinfo_pending` DISABLE KEYS */;
/*!40000 ALTER TABLE `mainlandpublicinfo_pending` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `mainlandpublicinfo_progress`
--

DROP TABLE IF EXISTS `mainlandpublicinfo_progress`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `mainlandpublicinfo_progress` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `PillarId` int DEFAULT NULL,
  `Count` int DEFAULT NULL,
  `MainlandPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MainlandPublicInfo_Id` (`MainlandPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `mainlandpublicinfo_progress`
--

LOCK TABLES `mainlandpublicinfo_progress` WRITE;
/*!40000 ALTER TABLE `mainlandpublicinfo_progress` DISABLE KEYS */;
/*!40000 ALTER TABLE `mainlandpublicinfo_progress` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `marksixpublicinfo`
--

DROP TABLE IF EXISTS `marksixpublicinfo`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `marksixpublicinfo` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `CurrentDraw` int DEFAULT NULL,
  `ServerId` int DEFAULT NULL,
  `CommitKey` varchar(255) DEFAULT NULL,
  PRIMARY KEY (`Id`)
) ENGINE=InnoDB AUTO_INCREMENT=27 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `marksixpublicinfo`
--

LOCK TABLES `marksixpublicinfo` WRITE;
/*!40000 ALTER TABLE `marksixpublicinfo` DISABLE KEYS */;
INSERT INTO `marksixpublicinfo` VALUES (26,15,1,'f5ac023a54844cc6855307f771f92b17');
/*!40000 ALTER TABLE `marksixpublicinfo` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `marksixpublicinfo_contributions`
--

DROP TABLE IF EXISTS `marksixpublicinfo_contributions`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `marksixpublicinfo_contributions` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ActorId` bigint DEFAULT NULL,
  `Value` bigint DEFAULT NULL,
  `MarkSixPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MarkSixPublicInfo_Id` (`MarkSixPublicInfo_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=17 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `marksixpublicinfo_contributions`
--

LOCK TABLES `marksixpublicinfo_contributions` WRITE;
/*!40000 ALTER TABLE `marksixpublicinfo_contributions` DISABLE KEYS */;
INSERT INTO `marksixpublicinfo_contributions` VALUES (15,1,740,26),(16,4,20,26);
/*!40000 ALTER TABLE `marksixpublicinfo_contributions` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `marksixpublicinfo_pending`
--

DROP TABLE IF EXISTS `marksixpublicinfo_pending`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `marksixpublicinfo_pending` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` bigint DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `OperationKey` varchar(255) DEFAULT NULL,
  `Draw` int DEFAULT NULL,
  `ContributionTotal` bigint DEFAULT NULL,
  `HasActor` tinyint(1) DEFAULT NULL,
  `MarkSixPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MarkSixPublicInfo_Id` (`MarkSixPublicInfo_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=6 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `marksixpublicinfo_pending`
--

LOCK TABLES `marksixpublicinfo_pending` WRITE;
/*!40000 ALTER TABLE `marksixpublicinfo_pending` DISABLE KEYS */;
/*!40000 ALTER TABLE `marksixpublicinfo_pending` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `marksixpublicinfo_pending_actor`
--

DROP TABLE IF EXISTS `marksixpublicinfo_pending_actor`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `marksixpublicinfo_pending_actor` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ActorId` bigint DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `Level` int DEFAULT NULL,
  `Job` int DEFAULT NULL,
  `Rebirth` int DEFAULT NULL,
  `Ascension` int DEFAULT NULL,
  `MarkSixPublicInfo_Pending_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MarkSixPublicInfo_Pending_Id` (`MarkSixPublicInfo_Pending_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `marksixpublicinfo_pending_actor`
--

LOCK TABLES `marksixpublicinfo_pending_actor` WRITE;
/*!40000 ALTER TABLE `marksixpublicinfo_pending_actor` DISABLE KEYS */;
/*!40000 ALTER TABLE `marksixpublicinfo_pending_actor` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `marksixpublicinfo_pending_actor_bets`
--

DROP TABLE IF EXISTS `marksixpublicinfo_pending_actor_bets`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `marksixpublicinfo_pending_actor_bets` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` bigint DEFAULT NULL,
  `At` int DEFAULT NULL,
  `MarkSixPublicInfo_Pending_Actor_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MarkSixPublicInfo_Pending_Actor_Id` (`MarkSixPublicInfo_Pending_Actor_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `marksixpublicinfo_pending_actor_bets`
--

LOCK TABLES `marksixpublicinfo_pending_actor_bets` WRITE;
/*!40000 ALTER TABLE `marksixpublicinfo_pending_actor_bets` DISABLE KEYS */;
/*!40000 ALTER TABLE `marksixpublicinfo_pending_actor_bets` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `marksixpublicinfo_pending_actor_bets_numbers`
--

DROP TABLE IF EXISTS `marksixpublicinfo_pending_actor_bets_numbers`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `marksixpublicinfo_pending_actor_bets_numbers` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` bigint DEFAULT NULL,
  `Value` int DEFAULT NULL,
  `MarkSixPublicInfo_Pending_Actor_Bets_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MarkSixPublicInfo_Pending_Actor_Bets_Id` (`MarkSixPublicInfo_Pending_Actor_Bets_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `marksixpublicinfo_pending_actor_bets_numbers`
--

LOCK TABLES `marksixpublicinfo_pending_actor_bets_numbers` WRITE;
/*!40000 ALTER TABLE `marksixpublicinfo_pending_actor_bets_numbers` DISABLE KEYS */;
/*!40000 ALTER TABLE `marksixpublicinfo_pending_actor_bets_numbers` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `marksixpublicinfo_periods`
--

DROP TABLE IF EXISTS `marksixpublicinfo_periods`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `marksixpublicinfo_periods` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Draw` int DEFAULT NULL,
  `StartAt` bigint DEFAULT NULL,
  `DrawAt` bigint DEFAULT NULL,
  `Pool` bigint DEFAULT NULL,
  `SystemTopUp` bigint DEFAULT NULL,
  `Settled` tinyint(1) DEFAULT NULL,
  `Carry` bigint DEFAULT NULL,
  `MarkSixPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MarkSixPublicInfo_Id` (`MarkSixPublicInfo_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=241 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `marksixpublicinfo_periods`
--

LOCK TABLES `marksixpublicinfo_periods` WRITE;
/*!40000 ALTER TABLE `marksixpublicinfo_periods` DISABLE KEYS */;
INSERT INTO `marksixpublicinfo_periods` VALUES (226,1,1795449600,1795564800,10000000,0,1,10000000,26),(227,2,1795564800,1795737600,20000000,0,1,20000000,26),(228,3,1795737600,1795824000,30000000,0,1,30000000,26),(229,4,1795824000,1796083200,40000000,0,1,40000000,26),(230,5,1796083200,1796256000,50000000,0,1,50000000,26),(231,6,1796256000,1796428800,60000000,0,1,60000000,26),(232,7,1796428800,1796688000,70000000,0,1,70000000,26),(233,8,1796688000,1796860800,80000000,0,1,80000000,26),(234,9,1796860800,1797033600,90000000,0,1,90000000,26),(235,10,1797033600,1797292800,100000000,0,1,100000000,26),(236,11,1797292800,1797465600,110000000,0,1,110000000,26),(237,12,1797465600,1797638400,120000760,0,1,120000760,26),(238,13,1797638400,1797897600,130000760,0,1,130000760,26),(239,14,1797897600,1798070400,140000760,0,1,140000760,26),(240,15,1798070400,1798243200,150000760,0,0,0,26);
/*!40000 ALTER TABLE `marksixpublicinfo_periods` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `marksixpublicinfo_periods_actors`
--

DROP TABLE IF EXISTS `marksixpublicinfo_periods_actors`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `marksixpublicinfo_periods_actors` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ActorId` bigint DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `Level` int DEFAULT NULL,
  `Job` int DEFAULT NULL,
  `Rebirth` int DEFAULT NULL,
  `Ascension` int DEFAULT NULL,
  `MarkSixPublicInfo_Periods_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MarkSixPublicInfo_Periods_Id` (`MarkSixPublicInfo_Periods_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `marksixpublicinfo_periods_actors`
--

LOCK TABLES `marksixpublicinfo_periods_actors` WRITE;
/*!40000 ALTER TABLE `marksixpublicinfo_periods_actors` DISABLE KEYS */;
/*!40000 ALTER TABLE `marksixpublicinfo_periods_actors` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `marksixpublicinfo_periods_actors_bets`
--

DROP TABLE IF EXISTS `marksixpublicinfo_periods_actors_bets`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `marksixpublicinfo_periods_actors_bets` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` bigint DEFAULT NULL,
  `At` int DEFAULT NULL,
  `MarkSixPublicInfo_Periods_Actors_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MarkSixPublicInfo_Periods_Actors_Id` (`MarkSixPublicInfo_Periods_Actors_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `marksixpublicinfo_periods_actors_bets`
--

LOCK TABLES `marksixpublicinfo_periods_actors_bets` WRITE;
/*!40000 ALTER TABLE `marksixpublicinfo_periods_actors_bets` DISABLE KEYS */;
/*!40000 ALTER TABLE `marksixpublicinfo_periods_actors_bets` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `marksixpublicinfo_periods_actors_bets_numbers`
--

DROP TABLE IF EXISTS `marksixpublicinfo_periods_actors_bets_numbers`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `marksixpublicinfo_periods_actors_bets_numbers` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` bigint DEFAULT NULL,
  `Value` int DEFAULT NULL,
  `MarkSixPublicInfo_Periods_Actors_Bets_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MarkSixPublicInfo_Periods_Actors_Bets_Id` (`MarkSixPublicInfo_Periods_Actors_Bets_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `marksixpublicinfo_periods_actors_bets_numbers`
--

LOCK TABLES `marksixpublicinfo_periods_actors_bets_numbers` WRITE;
/*!40000 ALTER TABLE `marksixpublicinfo_periods_actors_bets_numbers` DISABLE KEYS */;
/*!40000 ALTER TABLE `marksixpublicinfo_periods_actors_bets_numbers` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `marksixpublicinfo_periods_numbers`
--

DROP TABLE IF EXISTS `marksixpublicinfo_periods_numbers`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `marksixpublicinfo_periods_numbers` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` bigint DEFAULT NULL,
  `Value` int DEFAULT NULL,
  `MarkSixPublicInfo_Periods_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MarkSixPublicInfo_Periods_Id` (`MarkSixPublicInfo_Periods_Id`)
) ENGINE=InnoDB AUTO_INCREMENT=861 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `marksixpublicinfo_periods_numbers`
--

LOCK TABLES `marksixpublicinfo_periods_numbers` WRITE;
/*!40000 ALTER TABLE `marksixpublicinfo_periods_numbers` DISABLE KEYS */;
INSERT INTO `marksixpublicinfo_periods_numbers` VALUES (805,1,7,226),(806,2,5,226),(807,3,0,226),(808,4,6,226),(809,1,4,227),(810,2,4,227),(811,3,8,227),(812,4,0,227),(813,1,6,228),(814,2,2,228),(815,3,1,228),(816,4,5,228),(817,1,8,229),(818,2,3,229),(819,3,9,229),(820,4,4,229),(821,1,7,230),(822,2,9,230),(823,3,6,230),(824,4,1,230),(825,1,4,231),(826,2,6,231),(827,3,5,231),(828,4,1,231),(829,1,1,232),(830,2,6,232),(831,3,0,232),(832,4,7,232),(833,1,4,233),(834,2,6,233),(835,3,3,233),(836,4,6,233),(837,1,4,234),(838,2,4,234),(839,3,6,234),(840,4,2,234),(841,1,4,235),(842,2,6,235),(843,3,7,235),(844,4,6,235),(845,1,6,236),(846,2,3,236),(847,3,0,236),(848,4,0,236),(849,1,6,237),(850,2,1,237),(851,3,6,237),(852,4,9,237),(853,1,5,238),(854,2,9,238),(855,3,4,238),(856,4,2,238),(857,1,4,239),(858,2,9,239),(859,3,1,239),(860,4,0,239);
/*!40000 ALTER TABLE `marksixpublicinfo_periods_numbers` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `marksixpublicinfo_periods_prizes`
--

DROP TABLE IF EXISTS `marksixpublicinfo_periods_prizes`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `marksixpublicinfo_periods_prizes` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ActorId` bigint DEFAULT NULL,
  `MarkSixPublicInfo_Periods_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MarkSixPublicInfo_Periods_Id` (`MarkSixPublicInfo_Periods_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `marksixpublicinfo_periods_prizes`
--

LOCK TABLES `marksixpublicinfo_periods_prizes` WRITE;
/*!40000 ALTER TABLE `marksixpublicinfo_periods_prizes` DISABLE KEYS */;
/*!40000 ALTER TABLE `marksixpublicinfo_periods_prizes` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `marksixpublicinfo_periods_prizes_prizes`
--

DROP TABLE IF EXISTS `marksixpublicinfo_periods_prizes_prizes`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `marksixpublicinfo_periods_prizes_prizes` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` bigint DEFAULT NULL,
  `Hit` int DEFAULT NULL,
  `Lingfu` bigint DEFAULT NULL,
  `MarkSixPublicInfo_Periods_Prizes_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MarkSixPublicInfo_Periods_Prizes_Id` (`MarkSixPublicInfo_Periods_Prizes_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `marksixpublicinfo_periods_prizes_prizes`
--

LOCK TABLES `marksixpublicinfo_periods_prizes_prizes` WRITE;
/*!40000 ALTER TABLE `marksixpublicinfo_periods_prizes_prizes` DISABLE KEYS */;
/*!40000 ALTER TABLE `marksixpublicinfo_periods_prizes_prizes` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `marksixpublicinfo_periods_prizes_prizes_rewards`
--

DROP TABLE IF EXISTS `marksixpublicinfo_periods_prizes_prizes_rewards`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `marksixpublicinfo_periods_prizes_prizes_rewards` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` bigint DEFAULT NULL,
  `Type` int DEFAULT NULL,
  `RewardId` int DEFAULT NULL,
  `Count` bigint DEFAULT NULL,
  `MarkSixPublicInfo_Periods_Prizes_Prizes_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `MarkSixPublicInfo_Periods_Prizes_Prizes_Id` (`MarkSixPublicInfo_Periods_Prizes_Prizes_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `marksixpublicinfo_periods_prizes_prizes_rewards`
--

LOCK TABLES `marksixpublicinfo_periods_prizes_prizes_rewards` WRITE;
/*!40000 ALTER TABLE `marksixpublicinfo_periods_prizes_prizes_rewards` DISABLE KEYS */;
/*!40000 ALTER TABLE `marksixpublicinfo_periods_prizes_prizes_rewards` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `offlinehangupinfo`
--

DROP TABLE IF EXISTS `offlinehangupinfo`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `offlinehangupinfo` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ServerId` int DEFAULT NULL,
  `AccountId` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `OfflineAtUnixSeconds` bigint DEFAULT NULL,
  `Generation` bigint DEFAULT NULL,
  `BatchId` varchar(255) DEFAULT NULL,
  `Status` varchar(255) DEFAULT NULL,
  `LastCheckedAtUnixSeconds` bigint DEFAULT NULL,
  PRIMARY KEY (`Id`),
  UNIQUE KEY `UX_OfflineHangup_Account` (`ServerId`,`AccountId`)
) ENGINE=InnoDB AUTO_INCREMENT=1541 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `offlinehangupinfo`
--

LOCK TABLES `offlinehangupinfo` WRITE;
/*!40000 ALTER TABLE `offlinehangupinfo` DISABLE KEYS */;
INSERT INTO `offlinehangupinfo` VALUES (6,1,6,5,1797560613,1,'','Waiting',1798084904),(1532,1,4,3,1798075568,1,'','Waiting',1798084904),(1540,1,1,1,1798077298,1,'','Waiting',1798084904);
/*!40000 ALTER TABLE `offlinehangupinfo` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `publicstatecommitinfo`
--

DROP TABLE IF EXISTS `publicstatecommitinfo`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `publicstatecommitinfo` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ServerId` int DEFAULT NULL,
  `StateKind` varchar(255) DEFAULT NULL,
  `SnapshotId` int DEFAULT NULL,
  `CommitKey` varchar(255) DEFAULT NULL,
  `GraphHash` varchar(255) DEFAULT NULL,
  PRIMARY KEY (`Id`)
) ENGINE=InnoDB AUTO_INCREMENT=875 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `publicstatecommitinfo`
--

LOCK TABLES `publicstatecommitinfo` WRITE;
/*!40000 ALTER TABLE `publicstatecommitinfo` DISABLE KEYS */;
INSERT INTO `publicstatecommitinfo` VALUES (1,1,'MainlandPublicInfo',5,'3851e6f4bb3f4313adf3780ffc66d775','00379B0AFC2855BFF175A08CE5F35F932BEBD16F870BF9DB8691C67F4038B2F1'),(2,1,'FirstAchievementPublicInfo',1,'f1ff058a73184557b3045bd0d9bccfa2','EB8C70C015E184F65EBEE1EF3C0BCE252690DABE48AFFFAF2B3E0373556200C6'),(3,1,'FlippingFunPublicInfo',2,'fe0a5d31c0cf43b38772bf7523fd22d0','FAC689DBDC6DBAAD45159096D132C363625DD794029D6DDDAAC4DD3F2F215DDD'),(4,1,'MarkSixPublicInfo',3,'8995de8e155a4da891520b0ac2872f61','849D197995C3A0A8872C8FB2378AFC7098386D94142A2D3A92795EBF047D3173'),(5,1,'CountryWarPublicInfo',6,'f819ff5e0ed94b68a69d01b168c1a3f7','B1F203CFAE2E47D1B3A50BE0FBDAA9EDC3B50EB874E726A8C89DBA95D718B293');
/*!40000 ALTER TABLE `publicstatecommitinfo` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `publicstatesnapshot`
--

DROP TABLE IF EXISTS `publicstatesnapshot`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `publicstatesnapshot` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ServerId` int NOT NULL,
  `StateKind` varchar(64) NOT NULL,
  `CommitKey` varchar(64) NOT NULL,
  `GraphHash` char(64) NOT NULL,
  `Payload` mediumtext NOT NULL,
  PRIMARY KEY (`Id`),
  KEY `IX_ServerKind` (`ServerId`,`StateKind`)
) ENGINE=InnoDB AUTO_INCREMENT=7 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `publicstatesnapshot`
--

LOCK TABLES `publicstatesnapshot` WRITE;
/*!40000 ALTER TABLE `publicstatesnapshot` DISABLE KEYS */;
INSERT INTO `publicstatesnapshot` VALUES (1,1,'FirstAchievementPublicInfo','f1ff058a73184557b3045bd0d9bccfa2','EB8C70C015E184F65EBEE1EF3C0BCE252690DABE48AFFFAF2B3E0373556200C6','H4sIAAAAAAAECmJjVEgzTEszMLVINDc2tDAxNTVPMjYwMU1KMUixTEpOTks0YmVgYGBgZmRgYGAVYGBgYGP2ZmBgYAHxQYCJgZHDHgQMLUyZLzrzQ1QyMxFQGetCrMpMolXGEa0yh2iVr2WYUXzki9PvdwNZoCpBQcOGR6XjH0YUlbjD09KV2FCyIlqlB5pK3D766kusj74TrfIb0Sp/Eq3yB4pKAAAAAP//AwAtFXQn0gIAAA=='),(2,1,'FlippingFunPublicInfo','fe0a5d31c0cf43b38772bf7523fd22d0','FAC689DBDC6DBAAD45159096D132C363625DD794029D6DDDAAC4DD3F2F215DDD','H4sIAAAAAAAECmJjVEhLNUg0TTE2TDZITjMxTjK2MDc3SkozNzUyTksxMkoxYGVgYGAAE8yMDAwMAAAAAP//AwDslaD5MgAAAA=='),(3,1,'MarkSixPublicInfo','8995de8e155a4da891520b0ac2872f61','849D197995C3A0A8872C8FB2378AFC7098386D94142A2D3A92795EBF047D3173','H4sIAAAAAAAECmJjVLCwtDRNSbVINTQ1TTRJSbSwNDQ1MkgySEw2sjA3SjMzZGViYGBgY2FkgACWJyA+WIgFRDEwMLCIgEgGBgZmfgYGBlYQhxXEYgMzWRqmzQAJMTCDjGBhUGXLBnFZQboRxjKzg42Ems3ADNLKxsIMUgkyGESwsYC0gAAzG8hWmLkgpQxMjCwMySxgk2GqYPYz6BqCbGZgBhnOwnCCA6wK3X6QLjYWkBIQgHLB9oLs5wC7DqQGBMDCcHPh9kN9BlMFs7/h8EmI/SBtLA2SXFjtB3kJyX6QQ5D8DzIAyf8gK+Hmgjhg/0N9hm4/Q1QSyDSIn1gY+Piw2g/xIVghyMMgtyLZz4nqf5AVcHNh9sN8BpIEA1j8f/gFNhbiaoaNAljtR4t/iIUgV4AANHRgJoODgwVmLsx+mM9gqmD2M7RPBpsDNoSFIUQYq/0gXUjhD4kOsD5QcIDsQAp/UHTAzQXJgcMf6jOQSWAA87+sDlgI7EWWBg9xrPaDjMRtP8g8JPtBgcUCMxduP9RnYMtAAGo/w5YjYCFwFLM0vJbEaj9ICW77QQ5Ash8UOnBzYfbDfAYyCQyg9jd4xYKVgOOUpaFPhhj7QYYgpT+QhUj2g9IT3Fyw4UyMcJ+BtIIB1H6Gh1/BSpi5QKUGQ7MCMfZDLAR5GwTAAY5kP0gWbi7YcJD9UJ+h299Q3gdSz8DMDbZfTRmr/SAlSOEPshnJ/yBHINkP4sLNhdkP8xm6/T8E1EHphYGZB2z/SVVi7IckR7BFoPQPcR3MZEhMwsyF2w/1GUwVLPwrlu+H2M8Lsr9hryZW+0GmIPkfLf+DzETyPzj+YeaCdILCnwHqM5BakKNh9v+wjQAVbgzMfGD7E3Sw2g/Shdt+SHCA1IBMBgcLC8xcmP0wn8FUwewH6QBhcO3I0sCsD7EfJMRSceUD2G0QMxhYGqCug5sBjggAAAAA//8DAIgoM6GmBwAA'),(5,1,'MainlandPublicInfo','3851e6f4bb3f4313adf3780ffc66d775','00379B0AFC2855BFF175A08CE5F35F932BEBD16F870BF9DB8691C67F4038B2F1','H4sIAAAAAAAECmJjVDC2MDVMNUszSUoyTjMxNjROTEkzNrcwSEtLNjNLMTc3ZWVgYGBAI5gZGRgYAAAAAP//AwBzbGeYPAAAAA=='),(6,1,'CountryWarPublicInfo','f819ff5e0ed94b68a69d01b168c1a3f7','B1F203CFAE2E47D1B3A50BE0FBDAA9EDC3B50EB874E726A8C89DBA95D718B293','H4sIAAAAAAAECmJj5WFgYGBjZmBgYGCUMLYytDIyMDIzNDK0sDI2NDE0szI0sjI2YGNmxClvaWVgwMbMhC5vCdJvDNcPsgDFfLg8RD8Lmn4jA5B+hP2sOOUh+tnQ5Q1B+k2MYe5nxykP0c+BLm8E0m9oCNPPiVMeop8LXd4YpN8Ibj83TnmQfkaFNAtDy7Q001SD1BRLkyQzi0QzyxQDwyRDM4tkw0TjNHNWkAfYWEDRAAKg4GQAhQkDGwso6EEAHEdQMbA8AwMDOF6gYqAgBgFwXEDFwBRIHUgSzGFjAQUlCIDDHComCBIAqQNJgsUgBEicjZHHEJZuDI3MwFazsYLk2Zi3VzFA3Ao2jI15D4gP8gTYEWzMB0B8kAfADmBjvgTig0wAK2Jjvg3ig9wGUcSmacoIlgETqBabQ8SgFm8FaQS7GKQb6hCwxSDb2JhPgORBTLAgG/MpEB+kAerQsyA+SCtEkB3dYiOYj40MDMHmwCzeDdIIthhkOhvzXhAfbDGIYGPeD+KDpMAGQ0MApAFq8WmQPNhiMBEIshisHKydEdliI7A+mMXbQBqRLN4J4oM0gQk2iMPAJkGiZh9IHqQBbBEb80kQH2wnWDAIj8XGYHUwi7eANIItBtnGhmQxxCJw0IItBpnOxnwGpB6kASyIHMdgwWA8FptAjITG8WaQQWCLIQYjfAwSRfYxxGHgxAeSgloMjgqQVrCpzCF4LDYFJ3yYxYigBpnGxrwD5BCQHVCD0X0MTkwgpWCL2JgvgtSDLQZrCsVjsRm45IJZjO5jsEPAZoDCF5rKQUyoReAQAVsMIqCJEWFxGB6LzcFFIsxi9DgGZy+wxZA4RuRjiEXHQT4EMcGuYUNP1eF4LLYAl7Uwi8E+RIrjXSCDwRaDRKEGg30MIjALkMsg9WAfgxzKHIFuMXKNxwwqxGEWI3wM0ogcxyDT2CDZB2Qn1CHgEAC5Cew6aCoHKYUoSgJZjJBmRLbYElw7wCxGFJkg5cjZCWQbGyRoQUxki0BKwbZBQwBsMcjhzMm4LTYyYAZX/tDshAhqkEZMH4NLMrDFIAKaisEWg+IDIx+n4LHYkJkX1OqAWgxOTOA4hhgELplATLDpyGU1usUQhyLiGOztVDwWGzHzIVmMnp3ADgFbDCKQ4xhiMe58DHI+cxoei42Z+ZEsRg9qcKUBshNsEDSfguwEC0IrDbAdIB9CKw0QE6IoHY/FJswCSBaDfQgOapBuaBEJthgSlOAiEqvFIEGMOM5AsXjwtVFAXoW0XUEsBjaQJxlYwV5hyXDiyAaFBMTVYHlwSEDVgxWBSXDAs4FJaKiBwg4aYCATIXUDmASX1iAxBnBbBcyCWgAOZZCFIN0gmgFqPEgCSQykBmwvkhiICZYAMaB6QWaDJZDEQK0zsASSGKjhCJaAi4FsYGBjeTGZk6YBAGozgRw5CAMAFOQjOgBAaYiJEZEEQHyk5AjNKKBOERvLi5t8NE0noCYu2AGDNaNkaAvQNABATe1BGgDQjFIjSNMAADX5B2kAgKsBloxzQjQNAFDXY5AGAKioYGN5IS9C0wAAdYEGaQCAqk02loxCUZoGAKgrNkgDAOQsNpYXh8RoGgCgLiHIpkFYC4BaVWwsGSISNA0AUNd0kAYAqAk5ogMA1DxiYkQkARAf2iMAVxBgAVZoOnFWpWk6AY0kQOwDRwu4igY7EFRQgRyG3JBDEgOpAbsWSQzEBEuAGFC9ILPBEkhiIJ+BJZDEQLaDJeBiIBtAJcUUNZoGAGhEA+TIQVhSQJpLGc/UaRoAoJGVQRoA4NzA8sJck6YBABrhGaQBAMoDbCwZnVo0DQDQSNMgDQBQacDG8uKWNk0DADTiNUgDAOwsUN8aFgSgcpVF8dgH581eE8TARQQAAAD//wMArnpeKXUdAAA=');
/*!40000 ALTER TABLE `publicstatesnapshot` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `roleinfo`
--

DROP TABLE IF EXISTS `roleinfo`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `roleinfo` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `AccountId` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `ServerId` int DEFAULT NULL,
  `Slot` int DEFAULT NULL,
  `Name` varchar(12) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci DEFAULT NULL,
  `Job` int DEFAULT NULL,
  `Sex` int DEFAULT NULL,
  `Level` int DEFAULT NULL,
  `MapId` int DEFAULT NULL,
  `InstanceId` int DEFAULT NULL,
  `X` int DEFAULT NULL,
  `Y` int DEFAULT NULL,
  `Direction` int DEFAULT NULL,
  `Hp` bigint DEFAULT NULL,
  `HpMax` bigint DEFAULT NULL,
  `Mp` bigint DEFAULT NULL,
  `MpMax` bigint DEFAULT NULL,
  `Exp` bigint DEFAULT NULL,
  `StateJson` longtext CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci,
  `CreatedAt` bigint DEFAULT NULL,
  `LastLoginAt` bigint DEFAULT NULL,
  `LastLogoutAt` bigint DEFAULT NULL,
  PRIMARY KEY (`Id`),
  UNIQUE KEY `UX_RoleInfo_Actor` (`ActorId`),
  UNIQUE KEY `UX_RoleInfo_Slot` (`AccountId`,`ServerId`,`Slot`),
  UNIQUE KEY `UX_RoleInfo_Name` (`ServerId`,`Name`)
) ENGINE=InnoDB AUTO_INCREMENT=7 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `roleinfo`
--

LOCK TABLES `roleinfo` WRITE;
/*!40000 ALTER TABLE `roleinfo` DISABLE KEYS */;
INSERT INTO `roleinfo` VALUES (1,1,1,1,0,'?????185',3,0,1000,7003,50003,330,327,0,413628,3034866,30100,30100,0,'{\"Version\":2,\"Revision\":0,\"NextItemUid\":4194352,\"BagCapacity\":240,\"MedicineCooldownUntil\":0,\"Items\":[{\"Uid\":4194305,\"ItemId\":300001,\"Count\":51,\"Index\":1,\"BagType\":2,\"EquipSlot\":-1,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194306,\"ItemId\":300002,\"Count\":51,\"Index\":2,\"BagType\":2,\"EquipSlot\":-1,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194307,\"ItemId\":1000001,\"Count\":1,\"Index\":10,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194308,\"ItemId\":1000002,\"Count\":1,\"Index\":11,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194309,\"ItemId\":1000003,\"Count\":1,\"Index\":12,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194310,\"ItemId\":1000004,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":3,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194311,\"ItemId\":1000005,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":4,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194312,\"ItemId\":1000006,\"Count\":1,\"Index\":13,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194313,\"ItemId\":1000007,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":8,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194314,\"ItemId\":1000008,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":9,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194316,\"ItemId\":500009,\"Count\":1104,\"Index\":9,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194319,\"ItemId\":205001,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":118,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194322,\"ItemId\":207001,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":120,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194325,\"ItemId\":204001,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":117,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194326,\"ItemId\":1000041,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":0,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194328,\"ItemId\":1000053,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194331,\"ItemId\":1000056,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":6,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194333,\"ItemId\":1000042,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":2,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194335,\"ItemId\":1000042,\"Count\":1,\"Index\":15,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194336,\"ItemId\":270368,\"Count\":1,\"Index\":2,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194337,\"ItemId\":270369,\"Count\":2,\"Index\":1,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194338,\"ItemId\":12058,\"Count\":1,\"Index\":4,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194339,\"ItemId\":1000053,\"Count\":1,\"Index\":17,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194340,\"ItemId\":1000042,\"Count\":1,\"Index\":16,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194342,\"ItemId\":1000056,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":7,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194343,\"ItemId\":1000056,\"Count\":1,\"Index\":18,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194345,\"ItemId\":1000041,\"Count\":1,\"Index\":14,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194346,\"ItemId\":274501,\"Count\":1,\"Index\":6,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194347,\"ItemId\":271310,\"Count\":1,\"Index\":3,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194348,\"ItemId\":202000,\"Count\":15,\"Index\":8,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194349,\"ItemId\":201000,\"Count\":15,\"Index\":7,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}},{\"Uid\":4194351,\"ItemId\":270321,\"Count\":1,\"Index\":5,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"SupId\":0,\"Insured\":false,\"AutoInsure\":false,\"InsureFlag\":false,\"Attributes\":{}}],\"Currencies\":[{\"Type\":1,\"Amount\":60000},{\"Type\":33,\"Amount\":74000}],\"Tasks\":{\"AchievementTaskConfig/1\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/1\",\"Id\":100001,\"Progress\":3,\"State\":3,\"DayStamp\":0},\"AchievementTaskConfig/2\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/2\",\"Id\":100002,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/3\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/3\",\"Id\":100003,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/5\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/5\",\"Id\":100005,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/10\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/10\",\"Id\":100010,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/82\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/82\",\"Id\":250001,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/83\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/83\",\"Id\":250002,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/84\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/84\",\"Id\":250003,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/85\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/85\",\"Id\":250004,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/86\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/86\",\"Id\":250005,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/87\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/87\",\"Id\":250006,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/88\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/88\",\"Id\":250007,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/89\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/89\",\"Id\":250008,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/90\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/90\",\"Id\":250009,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/91\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/91\",\"Id\":250010,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/92\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/92\",\"Id\":250011,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/93\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/93\",\"Id\":250012,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/94\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/94\",\"Id\":250013,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/95\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/95\",\"Id\":250014,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/96\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/96\",\"Id\":250015,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/97\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/97\",\"Id\":250016,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/98\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/98\",\"Id\":250017,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/99\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/99\",\"Id\":250018,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/100\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/100\",\"Id\":250019,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/101\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/101\",\"Id\":250020,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/102\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/102\",\"Id\":250021,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/103\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/103\",\"Id\":250022,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/104\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/104\",\"Id\":250023,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/105\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/105\",\"Id\":250024,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/106\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/106\",\"Id\":250025,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/107\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/107\",\"Id\":250026,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/108\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/108\",\"Id\":250027,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/109\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/109\",\"Id\":240001,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"AchievementTaskConfig/133\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/133\",\"Id\":280001,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/135\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/135\",\"Id\":290002,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/138\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/138\",\"Id\":300001,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/139\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/139\",\"Id\":300002,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/140\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/140\",\"Id\":300003,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/1\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/1\",\"Id\":1,\"Progress\":10,\"State\":2,\"DayStamp\":0},\"GodsTransformTaskConfig/2\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/2\",\"Id\":2,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/3\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/3\",\"Id\":3,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/4\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/4\",\"Id\":4,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/5\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/5\",\"Id\":5,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/6\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/6\",\"Id\":6,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/7\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/7\",\"Id\":7,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/8\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/8\",\"Id\":8,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/9\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/9\",\"Id\":9,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/10\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/10\",\"Id\":10,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/11\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/11\",\"Id\":11,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/12\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/12\",\"Id\":12,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/13\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/13\",\"Id\":13,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/14\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/14\",\"Id\":14,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/15\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/15\",\"Id\":15,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/16\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/16\",\"Id\":16,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/17\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/17\",\"Id\":17,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/18\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/18\",\"Id\":18,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/19\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/19\",\"Id\":19,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/20\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/20\",\"Id\":20,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/21\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/21\",\"Id\":21,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/22\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/22\",\"Id\":22,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/23\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/23\",\"Id\":23,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/24\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/24\",\"Id\":24,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/25\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/25\",\"Id\":25,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/26\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/26\",\"Id\":26,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/27\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/27\",\"Id\":27,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/28\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/28\",\"Id\":28,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/29\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/29\",\"Id\":29,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/30\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/30\",\"Id\":30,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/31\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/31\",\"Id\":31,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/32\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/32\",\"Id\":32,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/33\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/33\",\"Id\":33,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/34\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/34\",\"Id\":34,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/35\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/35\",\"Id\":35,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/36\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/36\",\"Id\":36,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/37\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/37\",\"Id\":37,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/38\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/38\",\"Id\":38,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/39\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/39\",\"Id\":39,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/40\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/40\",\"Id\":40,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/41\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/41\",\"Id\":41,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/42\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/42\",\"Id\":42,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/43\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/43\",\"Id\":43,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/44\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/44\",\"Id\":44,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/45\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/45\",\"Id\":45,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/46\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/46\",\"Id\":46,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/47\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/47\",\"Id\":47,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/48\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/48\",\"Id\":48,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/49\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/49\",\"Id\":49,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/50\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/50\",\"Id\":50,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/51\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/51\",\"Id\":51,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/52\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/52\",\"Id\":52,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/53\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/53\",\"Id\":53,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/54\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/54\",\"Id\":54,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/55\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/55\",\"Id\":55,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/56\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/56\",\"Id\":56,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/57\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/57\",\"Id\":57,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/58\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/58\",\"Id\":58,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/59\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/59\",\"Id\":59,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/60\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/60\",\"Id\":60,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/61\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/61\",\"Id\":61,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/62\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/62\",\"Id\":62,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/63\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/63\",\"Id\":63,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/64\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/64\",\"Id\":64,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/65\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/65\",\"Id\":65,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/66\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/66\",\"Id\":66,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/67\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/67\",\"Id\":67,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/68\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/68\",\"Id\":68,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/69\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/69\",\"Id\":69,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/70\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/70\",\"Id\":70,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/71\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/71\",\"Id\":71,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/72\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/72\",\"Id\":72,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/73\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/73\",\"Id\":73,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/74\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/74\",\"Id\":74,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/75\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/75\",\"Id\":75,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/76\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/76\",\"Id\":76,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/77\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/77\",\"Id\":77,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/78\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/78\",\"Id\":78,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/79\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/79\",\"Id\":79,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/80\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/80\",\"Id\":80,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/81\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/81\",\"Id\":81,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/82\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/82\",\"Id\":82,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/83\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/83\",\"Id\":83,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/84\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/84\",\"Id\":84,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/85\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/85\",\"Id\":85,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/86\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/86\",\"Id\":86,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/87\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/87\",\"Id\":87,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/88\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/88\",\"Id\":88,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/89\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/89\",\"Id\":89,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/90\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/90\",\"Id\":90,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/91\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/91\",\"Id\":91,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/92\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/92\",\"Id\":92,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/93\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/93\",\"Id\":93,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/94\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/94\",\"Id\":94,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/95\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/95\",\"Id\":95,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/96\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/96\",\"Id\":96,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/97\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/97\",\"Id\":97,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/98\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/98\",\"Id\":98,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/99\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/99\",\"Id\":99,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/100\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/100\",\"Id\":100,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/101\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/101\",\"Id\":101,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/102\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/102\",\"Id\":102,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/103\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/103\",\"Id\":103,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/104\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/104\",\"Id\":104,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/105\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/105\",\"Id\":105,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/106\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/106\",\"Id\":106,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/107\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/107\",\"Id\":107,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/108\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/108\",\"Id\":108,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/109\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/109\",\"Id\":109,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/110\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/110\",\"Id\":110,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/111\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/111\",\"Id\":111,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/112\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/112\",\"Id\":112,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/113\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/113\",\"Id\":113,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/114\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/114\",\"Id\":114,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/115\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/115\",\"Id\":115,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"GodsTransformTaskConfig/116\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/116\",\"Id\":116,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/1\",\"Id\":1,\"Progress\":150,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/2\",\"Id\":2,\"Progress\":180,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/3\",\"Id\":3,\"Progress\":210,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/4\",\"Id\":4,\"Progress\":240,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/5\",\"Id\":5,\"Progress\":270,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/6\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/6\",\"Id\":6,\"Progress\":300,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/7\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/7\",\"Id\":7,\"Progress\":330,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/8\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/8\",\"Id\":8,\"Progress\":360,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/9\",\"Id\":9,\"Progress\":390,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/10\",\"Id\":10,\"Progress\":420,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/11\",\"Id\":11,\"Progress\":450,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/12\",\"Id\":12,\"Progress\":480,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/13\",\"Id\":13,\"Progress\":510,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/14\",\"Id\":14,\"Progress\":540,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/15\",\"Id\":15,\"Progress\":570,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/1/1/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/16\",\"Id\":16,\"Progress\":600,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/1\",\"Id\":1,\"Progress\":1,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/2\",\"Id\":2,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/3\",\"Id\":3,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/4\",\"Id\":4,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/5\",\"Id\":5,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/6\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/6\",\"Id\":6,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/7\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/7\",\"Id\":7,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/8\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/8\",\"Id\":8,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/9\",\"Id\":9,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/10\",\"Id\":10,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/11\",\"Id\":11,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/12\",\"Id\":12,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/13\",\"Id\":13,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/14\",\"Id\":14,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/15\",\"Id\":15,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/16\",\"Id\":16,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/17\",\"Id\":17,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/92/1/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/18\",\"Id\":18,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/95/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/95/1/1\",\"Id\":1,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/99/13/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/99/13/9\",\"Id\":9,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/99/13/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/99/13/11\",\"Id\":11,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/1/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/1/9\",\"Id\":9,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/1/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/1/10\",\"Id\":10,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/1/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/1/11\",\"Id\":11,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/2/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/2/9\",\"Id\":9,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/2/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/2/10\",\"Id\":10,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/2/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/2/11\",\"Id\":11,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/2/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/2/15\",\"Id\":15,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/3/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/3/2\",\"Id\":2,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/3/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/3/13\",\"Id\":13,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/3/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/3/14\",\"Id\":14,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/3/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/3/15\",\"Id\":15,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/3\",\"Id\":3,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/4\",\"Id\":4,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/11\",\"Id\":11,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/12\",\"Id\":12,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/13\",\"Id\":13,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/14\",\"Id\":14,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/15\",\"Id\":15,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/16\",\"Id\":16,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/17\",\"Id\":17,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/18\",\"Id\":18,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/19\",\"Id\":19,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/20\",\"Id\":20,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/21\",\"Id\":21,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/22\",\"Id\":22,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/23\",\"Id\":23,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/10/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/24\",\"Id\":24,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/3\",\"Id\":3,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/4\",\"Id\":4,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/11\",\"Id\":11,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/12\",\"Id\":12,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/13\",\"Id\":13,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/14\",\"Id\":14,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/15\",\"Id\":15,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/16\",\"Id\":16,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/17\",\"Id\":17,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/18\",\"Id\":18,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/19\",\"Id\":19,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/20\",\"Id\":20,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/21\",\"Id\":21,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/22\",\"Id\":22,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/23\",\"Id\":23,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/11/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/24\",\"Id\":24,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/3\",\"Id\":3,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/4\",\"Id\":4,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/11\",\"Id\":11,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/12\",\"Id\":12,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/13\",\"Id\":13,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/14\",\"Id\":14,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/15\",\"Id\":15,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/16\",\"Id\":16,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/17\",\"Id\":17,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/18\",\"Id\":18,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/19\",\"Id\":19,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/20\",\"Id\":20,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/21\",\"Id\":21,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/22\",\"Id\":22,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/23\",\"Id\":23,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/12/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/24\",\"Id\":24,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/3\",\"Id\":3,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/4\",\"Id\":4,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/11\",\"Id\":11,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/12\",\"Id\":12,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/13\",\"Id\":13,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/14\",\"Id\":14,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/15\",\"Id\":15,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/16\",\"Id\":16,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/17\",\"Id\":17,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/18\",\"Id\":18,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/19\",\"Id\":19,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/20\",\"Id\":20,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/21\",\"Id\":21,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/22\",\"Id\":22,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/23\",\"Id\":23,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/13/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/24\",\"Id\":24,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/130\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/130\",\"Id\":260013,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/129\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/129\",\"Id\":260012,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/128\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/128\",\"Id\":260011,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/127\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/127\",\"Id\":260010,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/126\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/126\",\"Id\":260009,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/125\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/125\",\"Id\":260008,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/7\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/7\",\"Id\":7,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/8\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/8\",\"Id\":8,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/9\",\"Id\":9,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/10\",\"Id\":10,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/11\",\"Id\":11,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/12\",\"Id\":12,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/13\",\"Id\":13,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/14\",\"Id\":14,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/15\",\"Id\":15,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/16\",\"Id\":16,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/17\",\"Id\":17,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/18\",\"Id\":18,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/19\",\"Id\":19,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/20\",\"Id\":20,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/21\",\"Id\":21,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/22\",\"Id\":22,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/23\",\"Id\":23,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/24\",\"Id\":24,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/25\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/25\",\"Id\":25,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/26\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/26\",\"Id\":26,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/27\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/27\",\"Id\":27,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/28\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/28\",\"Id\":28,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/29\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/29\",\"Id\":29,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/30\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/30\",\"Id\":30,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/31\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/31\",\"Id\":31,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/32\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/32\",\"Id\":32,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/33\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/33\",\"Id\":33,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/34\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/34\",\"Id\":34,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/35\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/35\",\"Id\":35,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/36\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/36\",\"Id\":36,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/37\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/37\",\"Id\":37,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/38\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/38\",\"Id\":38,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/39\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/39\",\"Id\":39,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/40\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/40\",\"Id\":40,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/41\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/41\",\"Id\":41,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/42\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/42\",\"Id\":42,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/43\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/43\",\"Id\":43,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/44\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/44\",\"Id\":44,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/45\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/45\",\"Id\":45,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/46\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/46\",\"Id\":46,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/47\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/47\",\"Id\":47,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/48\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/48\",\"Id\":48,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/49\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/49\",\"Id\":49,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/50\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/50\",\"Id\":50,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/51\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/51\",\"Id\":51,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/52\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/52\",\"Id\":52,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/53\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/53\",\"Id\":53,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/54\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/54\",\"Id\":54,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/55\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/55\",\"Id\":55,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/56\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/56\",\"Id\":56,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/57\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/57\",\"Id\":57,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/58\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/58\",\"Id\":58,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/59\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/59\",\"Id\":59,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/60\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/60\",\"Id\":60,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/61\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/61\",\"Id\":61,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/62\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/62\",\"Id\":62,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/63\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/63\",\"Id\":63,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/64\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/64\",\"Id\":64,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/65\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/65\",\"Id\":65,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/66\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/66\",\"Id\":66,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/67\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/67\",\"Id\":67,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/68\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/68\",\"Id\":68,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/69\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/69\",\"Id\":69,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/70\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/70\",\"Id\":70,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/71\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/71\",\"Id\":71,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/124\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/124\",\"Id\":260007,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/123\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/123\",\"Id\":260006,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/122\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/122\",\"Id\":260005,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/121\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/121\",\"Id\":260004,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/120\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/120\",\"Id\":260003,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/119\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/119\",\"Id\":260002,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/118\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/118\",\"Id\":260001,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/11\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/11\",\"Id\":210011,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/81\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/81\",\"Id\":230081,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/114\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/114\",\"Id\":240006,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"AchievementTaskConfig/115\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/115\",\"Id\":240007,\"Progress\":1,\"State\":1,\"DayStamp\":0},\"AchievementTaskConfig/117\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/117\",\"Id\":240009,\"Progress\":1,\"State\":1,\"DayStamp\":0},\"SystemTypeTaskConfig/126/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/3\",\"Id\":3,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/5\",\"Id\":5,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/6\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/6\",\"Id\":6,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/10\",\"Id\":10,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/11\",\"Id\":11,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/26\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/26\",\"Id\":26,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/27\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/27\",\"Id\":27,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/28\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/28\",\"Id\":28,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/29\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/29\",\"Id\":29,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/32\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/32\",\"Id\":32,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/34\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/34\",\"Id\":34,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/35\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/35\",\"Id\":35,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/39\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/39\",\"Id\":39,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/40\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/40\",\"Id\":40,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/55\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/55\",\"Id\":55,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/56\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/56\",\"Id\":56,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/57\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/57\",\"Id\":57,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/58\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/58\",\"Id\":58,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/59\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/59\",\"Id\":59,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/60\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/60\",\"Id\":60,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/61\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/61\",\"Id\":61,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/62\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/62\",\"Id\":62,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"AchievementTaskConfig/131\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/131\",\"Id\":260014,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"AchievementTaskConfig/132\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/132\",\"Id\":270000,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/1\",\"Id\":1,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/2\",\"Id\":2,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/3\",\"Id\":3,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/4\",\"Id\":4,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/5\",\"Id\":5,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/6\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/6\",\"Id\":6,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/7\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/7\",\"Id\":7,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/8\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/8\",\"Id\":8,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/9\",\"Id\":9,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/10\",\"Id\":10,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/11\",\"Id\":11,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/12\",\"Id\":12,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/13\",\"Id\":13,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/14\",\"Id\":14,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/15\",\"Id\":15,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/16\",\"Id\":16,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/17\",\"Id\":17,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/18\",\"Id\":18,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/19\",\"Id\":19,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/20\",\"Id\":20,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/21\",\"Id\":21,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/22\",\"Id\":22,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/23\",\"Id\":23,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/24\",\"Id\":24,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/25\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/25\",\"Id\":25,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/26\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/26\",\"Id\":26,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/27\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/27\",\"Id\":27,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/28\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/28\",\"Id\":28,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/29\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/29\",\"Id\":29,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/30\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/30\",\"Id\":30,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/31\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/31\",\"Id\":31,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/32\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/32\",\"Id\":32,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/33\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/33\",\"Id\":33,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/34\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/34\",\"Id\":34,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/35\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/35\",\"Id\":35,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/36\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/36\",\"Id\":36,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/37\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/37\",\"Id\":37,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/38\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/38\",\"Id\":38,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/39\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/39\",\"Id\":39,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/40\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/40\",\"Id\":40,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/41\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/41\",\"Id\":41,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/42\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/42\",\"Id\":42,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/43\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/43\",\"Id\":43,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/44\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/44\",\"Id\":44,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/45\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/45\",\"Id\":45,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/46\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/46\",\"Id\":46,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/47\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/47\",\"Id\":47,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/48\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/48\",\"Id\":48,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/49\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/49\",\"Id\":49,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/50\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/50\",\"Id\":50,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/51\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/51\",\"Id\":51,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/52\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/52\",\"Id\":52,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/53\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/53\",\"Id\":53,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/54\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/54\",\"Id\":54,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/55\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/55\",\"Id\":55,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/56\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/56\",\"Id\":56,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/57\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/57\",\"Id\":57,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/58\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/58\",\"Id\":58,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/59\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/59\",\"Id\":59,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/60\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/60\",\"Id\":60,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/61\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/61\",\"Id\":61,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/62\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/62\",\"Id\":62,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/63\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/63\",\"Id\":63,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/64\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/64\",\"Id\":64,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/65\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/65\",\"Id\":65,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/66\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/66\",\"Id\":66,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/67\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/67\",\"Id\":67,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/68\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/68\",\"Id\":68,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/69\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/69\",\"Id\":69,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/70\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/70\",\"Id\":70,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/71\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/71\",\"Id\":71,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/72\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/72\",\"Id\":72,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/73\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/73\",\"Id\":73,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/74\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/74\",\"Id\":74,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/75\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/75\",\"Id\":75,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/76\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/76\",\"Id\":76,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/77\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/77\",\"Id\":77,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/78\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/78\",\"Id\":78,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/79\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/79\",\"Id\":79,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/80\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/80\",\"Id\":80,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/81\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/81\",\"Id\":81,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/82\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/82\",\"Id\":82,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/83\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/83\",\"Id\":83,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/84\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/84\",\"Id\":84,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/85\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/85\",\"Id\":85,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/86\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/86\",\"Id\":86,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/87\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/87\",\"Id\":87,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/88\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/88\",\"Id\":88,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/89\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/89\",\"Id\":89,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/90\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/90\",\"Id\":90,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/91\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/91\",\"Id\":91,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/92\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/92\",\"Id\":92,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/93\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/93\",\"Id\":93,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/94\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/94\",\"Id\":94,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/95\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/95\",\"Id\":95,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/96\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/96\",\"Id\":96,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/97\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/97\",\"Id\":97,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/98\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/98\",\"Id\":98,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/99\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/99\",\"Id\":99,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/100\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/100\",\"Id\":100,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/101\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/101\",\"Id\":101,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/102\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/102\",\"Id\":102,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/103\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/103\",\"Id\":103,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/104\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/104\",\"Id\":104,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/105\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/105\",\"Id\":105,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/106\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/106\",\"Id\":106,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/107\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/107\",\"Id\":107,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/108\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/108\",\"Id\":108,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/109\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/109\",\"Id\":109,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/110\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/110\",\"Id\":110,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/111\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/111\",\"Id\":111,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/112\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/112\",\"Id\":112,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/113\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/113\",\"Id\":113,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/114\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/114\",\"Id\":114,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/115\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/115\",\"Id\":115,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/116\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/116\",\"Id\":116,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/117\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/117\",\"Id\":117,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/118\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/118\",\"Id\":118,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/119\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/119\",\"Id\":119,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/120\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/120\",\"Id\":120,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/121\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/121\",\"Id\":121,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/122\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/122\",\"Id\":122,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/123\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/123\",\"Id\":123,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/124\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/124\",\"Id\":124,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/125\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/125\",\"Id\":125,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/126\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/126\",\"Id\":126,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/127\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/127\",\"Id\":127,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/128\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/128\",\"Id\":128,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/129\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/129\",\"Id\":129,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/130\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/130\",\"Id\":130,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/131\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/131\",\"Id\":131,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/132\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/132\",\"Id\":132,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/133\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/133\",\"Id\":133,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/134\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/134\",\"Id\":134,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/135\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/135\",\"Id\":135,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/136\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/136\",\"Id\":136,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/137\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/137\",\"Id\":137,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/138\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/138\",\"Id\":138,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/139\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/139\",\"Id\":139,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/140\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/140\",\"Id\":140,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/141\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/141\",\"Id\":141,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/142\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/142\",\"Id\":142,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/143\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/143\",\"Id\":143,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/144\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/144\",\"Id\":144,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/145\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/145\",\"Id\":145,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/146\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/146\",\"Id\":146,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/147\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/147\",\"Id\":147,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/148\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/148\",\"Id\":148,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/149\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/149\",\"Id\":149,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/150\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/150\",\"Id\":150,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/151\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/151\",\"Id\":151,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/152\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/152\",\"Id\":152,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/153\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/153\",\"Id\":153,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/154\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/154\",\"Id\":154,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/155\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/155\",\"Id\":155,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/156\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/156\",\"Id\":156,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/157\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/157\",\"Id\":157,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/158\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/158\",\"Id\":158,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/159\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/159\",\"Id\":159,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/160\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/160\",\"Id\":160,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/161\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/161\",\"Id\":161,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/162\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/162\",\"Id\":162,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/163\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/163\",\"Id\":163,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/164\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/164\",\"Id\":164,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/165\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/165\",\"Id\":165,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/166\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/166\",\"Id\":166,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/167\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/167\",\"Id\":167,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/168\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/168\",\"Id\":168,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/169\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/169\",\"Id\":169,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/170\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/170\",\"Id\":170,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/171\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/171\",\"Id\":171,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/172\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/172\",\"Id\":172,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/173\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/173\",\"Id\":173,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/174\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/174\",\"Id\":174,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/175\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/175\",\"Id\":175,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/176\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/176\",\"Id\":176,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/177\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/177\",\"Id\":177,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/178\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/178\",\"Id\":178,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/179\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/179\",\"Id\":179,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/180\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/180\",\"Id\":180,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/181\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/181\",\"Id\":181,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/182\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/182\",\"Id\":182,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/183\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/183\",\"Id\":183,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/184\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/184\",\"Id\":184,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/185\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/185\",\"Id\":185,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/186\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/186\",\"Id\":186,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/187\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/187\",\"Id\":187,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/188\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/188\",\"Id\":188,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/189\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/189\",\"Id\":189,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/190\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/190\",\"Id\":190,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/191\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/191\",\"Id\":191,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/192\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/192\",\"Id\":192,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/193\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/193\",\"Id\":193,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/194\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/194\",\"Id\":194,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/195\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/195\",\"Id\":195,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/196\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/196\",\"Id\":196,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/197\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/197\",\"Id\":197,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/198\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/198\",\"Id\":198,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/199\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/199\",\"Id\":199,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/200\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/200\",\"Id\":200,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/201\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/201\",\"Id\":201,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/202\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/202\",\"Id\":202,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/203\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/203\",\"Id\":203,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/204\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/204\",\"Id\":204,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/205\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/205\",\"Id\":205,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/206\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/206\",\"Id\":206,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/207\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/207\",\"Id\":207,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/208\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/208\",\"Id\":208,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/209\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/209\",\"Id\":209,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/210\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/210\",\"Id\":210,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/211\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/211\",\"Id\":211,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/212\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/212\",\"Id\":212,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/213\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/213\",\"Id\":213,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/214\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/214\",\"Id\":214,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/215\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/215\",\"Id\":215,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/216\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/216\",\"Id\":216,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/217\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/217\",\"Id\":217,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/218\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/218\",\"Id\":218,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/219\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/219\",\"Id\":219,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/220\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/220\",\"Id\":220,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/221\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/221\",\"Id\":221,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/222\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/222\",\"Id\":222,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/223\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/223\",\"Id\":223,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/224\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/224\",\"Id\":224,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/225\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/225\",\"Id\":225,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/226\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/226\",\"Id\":226,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/227\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/227\",\"Id\":227,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/228\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/228\",\"Id\":228,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/229\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/229\",\"Id\":229,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/230\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/230\",\"Id\":230,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/231\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/231\",\"Id\":231,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/232\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/232\",\"Id\":232,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/233\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/233\",\"Id\":233,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/234\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/234\",\"Id\":234,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/235\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/235\",\"Id\":235,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/91/1/236\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/91/1/236\",\"Id\":236,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/96/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/96/1/1\",\"Id\":1,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/1/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/1/12\",\"Id\":12,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/2/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/2/12\",\"Id\":12,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/3/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/3/16\",\"Id\":16,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/3/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/3/22\",\"Id\":22,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/4/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/4/20\",\"Id\":20,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/100/5/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/5/15\",\"Id\":15,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/1\",\"Id\":1,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/2\",\"Id\":2,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/3\",\"Id\":3,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/4\",\"Id\":4,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/5\",\"Id\":5,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/121/1/6\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/6\",\"Id\":6,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/122/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/1\",\"Id\":1,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/122/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/2\",\"Id\":2,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/122/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/3\",\"Id\":3,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/122/1/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/4\",\"Id\":4,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/122/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/5\",\"Id\":5,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/122/1/6\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/6\",\"Id\":6,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/122/1/7\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/7\",\"Id\":7,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/122/1/8\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/8\",\"Id\":8,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/124/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/124/1/1\",\"Id\":1,\"Progress\":0,\"State\":0,\"DayStamp\":0},\"SystemTypeTaskConfig/126/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/2\",\"Id\":2,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/126/1/31\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/126/1/31\",\"Id\":31,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/128/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/128/1/1\",\"Id\":1,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/128/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/128/1/2\",\"Id\":2,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/128/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/128/1/3\",\"Id\":3,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/128/1/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/128/1/4\",\"Id\":4,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/128/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/128/1/5\",\"Id\":5,\"Progress\":0,\"State\":0,\"DayStamp\":20261222},\"SystemTypeTaskConfig/129/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/129/1/1\",\"Id\":1,\"Progress\":0,\"State\":0,\"DayStamp\":0}},\"Claims\":[\"new-role:starter-items:v1\",\"country-war:1:cleanup:1\",\"country-war:2:cleanup:1\",\"novice-gift:1\",\"novice-gift:2\",\"novice-gift:3\",\"task:AchievementTaskConfig/1\",\"pickup:70786bf3927947fdb1be1651324fe2c4:3\",\"pickup:70786bf3927947fdb1be1651324fe2c4:2\",\"pickup:70786bf3927947fdb1be1651324fe2c4:4\",\"pickup:70786bf3927947fdb1be1651324fe2c4:6\",\"pickup:70786bf3927947fdb1be1651324fe2c4:5\",\"pickup:70786bf3927947fdb1be1651324fe2c4:8\",\"pickup:70786bf3927947fdb1be1651324fe2c4:7\",\"pickup:70786bf3927947fdb1be1651324fe2c4:9\",\"pickup:70786bf3927947fdb1be1651324fe2c4:10\",\"pickup:70786bf3927947fdb1be1651324fe2c4:12\",\"pickup:70786bf3927947fdb1be1651324fe2c4:11\",\"pickup:70786bf3927947fdb1be1651324fe2c4:13\",\"pickup:70786bf3927947fdb1be1651324fe2c4:14\",\"task:GodsTransformTaskConfig/1\",\"pickup:70786bf3927947fdb1be1651324fe2c4:15\",\"pickup:70786bf3927947fdb1be1651324fe2c4:16\"],\"YaochiGoddessDrops\":{},\"OpenSystems\":[1054,1143,277,558,247,424,468,958,1099,714,655,677,274,723,854,878,955,742,1091,1092,642,645,657,696,733,910,650,686,648,643,685,226,602,658,601,641,2,18,630,731,900,905,906,946,1039,951,557,769,662,571,588,737,656,497,749,338],\"CancelledSpecialAttributes\":[],\"Counters\":{\"ascension:extra-level\":0,\"stronger:treasure:world-journey-start:lo\":0,\"stronger:treasure:world-journey-start:hi\":0,\"stronger:treasure:world-journey-until:lo\":0,\"stronger:treasure:world-journey-until:hi\":0,\"heaven-trial:day\":20261222,\"heaven-trial:success\":0,\"heaven-trial:resets\":0,\"client-setting:256\":1,\"client-setting:231\":1,\"level-system:230:1\":1,\"client-setting:46\":1102,\"client-setting:207\":0,\"client-setting:237\":1797920442,\"client-setting:238\":0,\"client-setting:250\":0,\"client-setting:251\":0,\"client-setting:252\":0,\"client-setting:270\":0,\"client-setting:272\":0,\"client-setting:328\":0,\"client-setting:247\":0,\"boss-reminder:26611:26611:780001\":1,\"boss-reminder:26612:26612:780002\":1,\"boss-reminder:26613:26613:780003\":1,\"boss-reminder:26614:26614:780004\":1,\"boss-reminder:302001:302001:39104\":1,\"boss-reminder:302002:302002:39105\":1,\"boss-reminder:302002:302002:39106\":1,\"client-setting:347\":0,\"recycle:auto\":1,\"mainland:land\":1,\"mainland:entered:1\":1,\"client-setting:329\":1,\"act8890:got:2\":1,\"act8890:turn\":1,\"act8890:index\":2,\"act8890:state\":1,\"act8890:free\":1,\"level-system:240:1\":1,\"lds:box:lv:1\":1},\"HotKeys\":{},\"GuildId\":0,\"GuildName\":\"\",\"Attributes\":{},\"BaseCritChance\":1000.0,\"Buffs\":{},\"Privileges\":{\"5\":{\"Id\":5,\"EndTime\":1955236754.0,\"Count\":0},\"7\":{\"Id\":7,\"EndTime\":1955236755.0,\"Count\":0},\"391\":{\"Id\":391,\"EndTime\":2270596757.0,\"Count\":0}},\"AIAssist\":{\"ActivateCount\":0,\"RenewCount\":0,\"DailyAwardDate\":0},\"Skills\":{\"1\":{\"Index\":1,\"Level\":1,\"IsGod\":0}},\"RebirthLevel\":0,\"ExtraRebirthLevel\":0,\"ExtraLevel\":0,\"Recharge\":{\"ItemDayStamp\":0,\"DayItemAmount\":0,\"TotalItemAmount\":0,\"CardDayStamp\":20261218,\"DayCardAmount\":2000,\"DayGoldShoppingAmount\":0,\"GoldShoppingDayStamp\":0,\"TotalCardAmount\":2000,\"RealClaimDay\":0,\"RealBackfillPaidAmount\":0,\"NormalFirstPurchases\":[],\"GoldFirstPurchases\":[],\"PurchaseSequence\":0,\"LastPurchaseKey\":\"\",\"NormalLimitGifts\":{},\"AddUpBought\":{},\"AddUpClaimed\":{},\"TenfoldRechargeIds\":[],\"TokenFirstPurchases\":[],\"DayRechargeDayStamp\":0,\"DayRechargeClaimed\":{},\"PrivilegeGiftRounds\":[]},\"Activities\":{\"Progress\":{\"63:1\":1000,\"63:2\":1000,\"63:3\":1000,\"63:4\":1000,\"63:5\":1000,\"63:6\":1000,\"63:7\":1000,\"63:8\":1000,\"63:9\":1000,\"63:10\":1000,\"63:11\":1000,\"63:12\":1000,\"64:1\":0,\"64:2\":0,\"64:3\":0,\"64:4\":0,\"64:5\":0,\"64:6\":0,\"64:7\":0,\"64:8\":0,\"64:9\":0,\"64:10\":0,\"64:11\":0,\"64:12\":0,\"1221:1\":0,\"1221:2\":0,\"1221:3\":0,\"1221:4\":0,\"1221:5\":0,\"1221:6\":0,\"1221:7\":0,\"1221:8\":0,\"1221:9\":0,\"1221:10\":0,\"62:1\":0,\"62:2\":0,\"62:3\":0,\"62:4\":2,\"62:5\":0,\"65:1\":11,\"172:1\":0,\"172:2\":0,\"172:3\":0,\"172:4\":0,\"172:5\":0,\"172:6\":0,\"172:7\":0,\"8891:1\":0,\"8891:2\":0,\"8891:3\":0,\"8891:4\":0,\"8891:5\":0,\"8891:6\":0,\"8891:7\":0,\"login-reward:19:days\":8,\"fire-task:81:loginDays\":2},\"Claimed\":[\"66:1\",\"66:2\"],\"OnlineSeconds\":8379,\"SevenDayOpened\":true,\"SevenDayUnlocked\":false,\"SevenDayOnline\":[1800,1800,244,237,237,237,0],\"SevenDayDigits\":[-1,-1,-1,-1,-1,-1,-1],\"SevenDayFinalClaimed\":false},\"RedPackets\":{\"DayKey\":20261222,\"Pending\":0,\"DailyOpened\":0,\"TotalOpened\":0,\"LifetimeOpened\":0,\"RewardGroup\":1,\"FirstFlags\":0,\"SecondFlags\":0,\"CompletedGroups\":0,\"LostCount\":0,\"AutoOpened\":0,\"LastOpenSequence\":0,\"RecentOpens\":[]},\"FlyingSword\":{\"Unlocked\":false,\"Level\":0,\"Experience\":0,\"SelfBallExperience\":12,\"OverflowExperience\":0,\"AwardedLevels\":[],\"Day\":20261222,\"SelfClaimedExperience\":0,\"AutoClaimedExperience\":0,\"ExperienceRemainder\":0,\"SwordDanceEndAt\":0,\"ZhanPoLevel\":0,\"SelfBallCapacityBonus\":0,\"GuildBallCapacityBonus\":0,\"Adventure\":{\"Slots\":{\"1\":{\"Id\":1,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"2\":{\"Id\":2,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"3\":{\"Id\":3,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"4\":{\"Id\":4,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"5\":{\"Id\":5,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"6\":{\"Id\":6,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"7\":{\"Id\":7,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"8\":{\"Id\":8,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"9\":{\"Id\":9,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"10\":{\"Id\":10,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"11\":{\"Id\":11,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"12\":{\"Id\":12,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"13\":{\"Id\":13,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"14\":{\"Id\":14,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"15\":{\"Id\":15,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"16\":{\"Id\":16,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"17\":{\"Id\":17,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"18\":{\"Id\":18,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"19\":{\"Id\":19,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"20\":{\"Id\":20,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"21\":{\"Id\":21,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"22\":{\"Id\":22,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"23\":{\"Id\":23,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"24\":{\"Id\":24,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]}},\"PaidRefreshCount\":0,\"LastTrainingAtUnixSeconds\":1797923351,\"TrainingExperienceRemainder\":0,\"LevelRewardBaseline\":0,\"Growth\":{}}},\"RedPacketActivities\":{\"Day\":20261222,\"LastRealLoginDay\":6,\"LoginDays\":4,\"OnlineSeconds\":8379,\"LoginClaimed\":[2,1],\"OnlineLoginClaimed\":[1,4],\"DrawTurn\":1,\"DrawCount\":0,\"DrawRecord\":0,\"PendingDrawIndex\":0,\"DrawDailyClaimed\":false,\"BossTotalScore\":0,\"BossDailyScore\":0,\"BossTotalClaimed\":[],\"BossTotalSecondClaimed\":[],\"BossDailyClaimed\":[],\"BossDailySecondClaimed\":[],\"MainlandClaimed\":[]},\"MarkSix\":{\"CurrentDraw\":14,\"BetEndAt\":1798069800,\"Periods\":{\"12\":{\"ExtraTickets\":0,\"Bets\":[],\"RealRecharge\":2000,\"RechargeClaimed\":false,\"PrizeClaimed\":false},\"14\":{\"ExtraTickets\":0,\"Bets\":[],\"RealRecharge\":0,\"RechargeClaimed\":false,\"PrizeClaimed\":false}},\"ContributionTotal\":740,\"LastPublicOperation\":\"mark-six:0e94e87ce14341b7840f66f6f59a5984\"},\"FlippingFun\":{\"Round\":0,\"Points\":[0,0,0,0,0,0,0,0,0],\"Deck\":[],\"Guaranteed\":false,\"Settled\":false,\"AwaitingSettlement\":false,\"Blessing\":0,\"RewardId\":0,\"LastPublicOperation\":\"\"},\"SnFlippingFun\":{\"Round\":0,\"Points\":[0,0,0,0,0,0,0,0,0],\"Deck\":[],\"Settled\":false,\"RewardId\":0,\"DrawCount\":0,\"AwaitingSettlement\":false,\"Records\":[]},\"WarSoul\":{\"CurSoulId\":0,\"PublicSkillCd\":0,\"Souls\":{},\"CollectMark\":0,\"BattleSoulId\":0,\"BattleEndUnixMs\":0,\"AssistEndUnixMs\":0},\"FiveElementsGift\":{\"Groups\":{}},\"FortuneSign\":{\"Round\":1,\"SelectedBigAward\":1,\"DayStamp\":0,\"TodayLiteralUsed\":false,\"TodayPracticalUsed\":false,\"AwardIndexes\":[],\"LiteralResultRound\":0,\"LiteralResultIndexes\":[],\"PracticalResultRound\":0,\"PracticalResultIndexes\":[]},\"Collection\":{\"AcquiredItems\":[1000041,1000053,1000056,1000042],\"ClaimedSuits\":[],\"ClaimedMaps\":[]},\"Sponsor\":{\"Active\":[]},\"SubJob\":0,\"GrowthPills\":{},\"PermanentItems\":{\"Uses\":{},\"Rolls\":[]},\"Dress\":{\"Activated\":{\"216\":{\"Id\":216,\"Level\":1,\"ActivatedAt\":1797556762,\"ExpiresAt\":0},\"259\":{\"Id\":259,\"Level\":1,\"ActivatedAt\":1797556763,\"ExpiresAt\":0}},\"PermanentActivatedIds\":[216,259],\"AcquiredIds\":[216,259],\"WornByPosition\":{\"1\":216,\"2\":259},\"Growth\":{\"216\":{},\"259\":{}},\"SwordState\":0},\"Titles\":{\"Activated\":{\"568\":{\"Id\":568,\"Level\":1,\"ActivatedAt\":1797921616,\"ExpiresAt\":0}},\"PermanentActivatedIds\":[568],\"AcquiredIds\":[568],\"WornTitleId\":0,\"ChatTitleId\":0,\"Growth\":{\"568\":{}}},\"DragonDungeons\":{\"Day\":20261222,\"DharmaUsed\":0,\"DharmaRewardRounds\":0,\"DharmaRetroactiveGranted\":[],\"SoulUsed\":0,\"SoulFreeAttemptsUsed\":[],\"SoulCleared\":[],\"SoulSweepUnlocked\":[],\"Active\":null},\"AscensionRoad\":{\"Progress\":{},\"ProgressDay\":20261222,\"PreviousDayProgress\":{},\"SweepDay\":0,\"SweepsUsed\":0,\"FailCount\":0,\"CooldownUntilUnixMilliseconds\":0,\"Challenge\":null},\"PlatformRewards\":{\"Claims\":{\"3\":{\"Count\":1,\"Period\":0,\"Param\":0.0}}},\"PrimordialDraw\":{\"PoolId\":1,\"Rewards\":[],\"PersonalLogs\":[],\"ServerLogs\":[]},\"AutoPlay\":{\"Maps\":[],\"TargetType\":0,\"Values\":{\"3\":0,\"4\":0,\"9\":0},\"AutoPlayMaps\":{},\"Settings\":{},\"OfflineMaps\":[],\"MainTask\":1,\"FirstClick\":1,\"OfflineChangeTime\":3600},\"OfflineHangup\":{\"Items\":[],\"Currencies\":[],\"AccumulatedSeconds\":0,\"StartedAtUnixSeconds\":0,\"BatchId\":\"\",\"Paused\":false,\"PauseReason\":\"\",\"RecycledCount\":0,\"SmeltedCount\":0},\"Mail\":{\"NextUid\":1,\"Mails\":[],\"DeliveryKeys\":[]},\"CountryWarPass\":{\"Season\":3,\"Story\":1,\"Round\":1,\"PassCycle\":1,\"PassStartTime\":1795449600,\"Level\":1,\"Experience\":0,\"EndTime\":1798041600,\"FreeClaimed\":[],\"DayFlagDay\":20261222,\"DayFlag\":0,\"TaskDay\":20261222,\"LoginDays\":[20261217,20261218,20261219,20261222],\"RealRechargeAtStart\":0},\"ImperiumBattlePass\":{\"SeasonId\":2,\"Round\":2,\"Level\":1,\"Experience\":0,\"Advanced\":0,\"FreeClaimed\":[],\"AdvancedClaimed\":[],\"ExpRewardFlag\":0},\"ImperiumTroops\":{\"SeasonId\":0,\"Troops\":0,\"DailyTroops\":0,\"SeasonTroops\":0,\"DailyStamp\":0,\"YesterdayTroops\":0,\"YesterdayStamp\":0,\"LastRecoverTime\":0,\"LastDispatchOperation\":\"\",\"Dispatches\":[]},\"ImperiumCamp\":{\"SeasonId\":0,\"ZoneId\":0,\"CampId\":0},\"ImperiumTabRewardFlag\":0,\"ImperiumFirstOccupyFlag\":0,\"ImperiumDailyRewardDate\":0,\"ImperiumDailyRewardNodes\":[],\"ImperiumFarmRewardDate\":0,\"ImperiumFarmRewardCodes\":[],\"FirstAchievements\":{\"Achieved\":[\"74:1000041\",\"74:1000042\"],\"Winners\":[],\"Claimed\":[\"74:1000041\",\"74:1000042\"],\"LastPublicOperation\":\"\"},\"CountryWar\":{\"Season\":3,\"Story\":0,\"Camp\":0,\"Guide\":0,\"GiftMask\":0,\"PositionClaimed\":false,\"PositionDay\":0,\"NpcClaimed\":false,\"FirstClaimed\":[],\"TransferUntil\":0,\"Events\":[],\"Projections\":[]},\"PkMode\":2}',1797504144,1797923339,1797923353),(3,4,3,1,0,'閸曞洤锛?787',1,0,141,7003,50003,328,335,6,246029,246029,4300,4300,0,'{\"Version\":2,\"Revision\":0,\"NextItemUid\":12582934,\"BagCapacity\":240,\"MedicineCooldownUntil\":0,\"Items\":[{\"Uid\":12582913,\"ItemId\":300001,\"Count\":51,\"Index\":1,\"BagType\":2,\"EquipSlot\":-1,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":12582914,\"ItemId\":300002,\"Count\":51,\"Index\":2,\"BagType\":2,\"EquipSlot\":-1,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":12582915,\"ItemId\":1000001,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":0,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":12582916,\"ItemId\":1000002,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":2,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":12582917,\"ItemId\":1000003,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":1,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":12582918,\"ItemId\":1000004,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":3,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":12582919,\"ItemId\":1000005,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":4,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":12582920,\"ItemId\":1000006,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":6,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":12582921,\"ItemId\":1000007,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":8,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":12582922,\"ItemId\":1000008,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":9,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":12582924,\"ItemId\":500009,\"Count\":1104,\"Index\":1,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":12582927,\"ItemId\":205001,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":118,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":12582930,\"ItemId\":207001,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":120,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":12582933,\"ItemId\":204001,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":117,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}}],\"Currencies\":[],\"Tasks\":{\"AchievementTaskConfig/1\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/1\",\"Id\":100001,\"Progress\":3,\"State\":3},\"AchievementTaskConfig/2\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/2\",\"Id\":100002,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/3\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/3\",\"Id\":100003,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/5\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/5\",\"Id\":100005,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/10\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/10\",\"Id\":100010,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/82\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/82\",\"Id\":250001,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/83\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/83\",\"Id\":250002,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/84\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/84\",\"Id\":250003,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/85\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/85\",\"Id\":250004,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/86\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/86\",\"Id\":250005,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/87\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/87\",\"Id\":250006,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/88\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/88\",\"Id\":250007,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/89\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/89\",\"Id\":250008,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/90\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/90\",\"Id\":250009,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/91\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/91\",\"Id\":250010,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/92\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/92\",\"Id\":250011,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/93\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/93\",\"Id\":250012,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/94\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/94\",\"Id\":250013,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/95\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/95\",\"Id\":250014,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/96\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/96\",\"Id\":250015,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/97\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/97\",\"Id\":250016,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/98\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/98\",\"Id\":250017,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/99\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/99\",\"Id\":250018,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/100\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/100\",\"Id\":250019,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/101\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/101\",\"Id\":250020,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/102\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/102\",\"Id\":250021,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/103\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/103\",\"Id\":250022,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/104\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/104\",\"Id\":250023,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/105\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/105\",\"Id\":250024,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/106\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/106\",\"Id\":250025,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/107\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/107\",\"Id\":250026,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/108\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/108\",\"Id\":250027,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/109\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/109\",\"Id\":240001,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/133\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/133\",\"Id\":280001,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/135\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/135\",\"Id\":290002,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/138\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/138\",\"Id\":300001,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/139\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/139\",\"Id\":300002,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/140\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/140\",\"Id\":300003,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/1\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/1\",\"Id\":1,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/2\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/2\",\"Id\":2,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/3\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/4\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/5\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/5\",\"Id\":5,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/6\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/6\",\"Id\":6,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/7\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/7\",\"Id\":7,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/8\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/8\",\"Id\":8,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/9\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/9\",\"Id\":9,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/10\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/10\",\"Id\":10,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/11\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/12\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/12\",\"Id\":12,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/13\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/14\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/15\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/16\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/16\",\"Id\":16,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/17\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/17\",\"Id\":17,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/18\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/18\",\"Id\":18,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/19\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/19\",\"Id\":19,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/20\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/20\",\"Id\":20,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/21\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/21\",\"Id\":21,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/22\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/22\",\"Id\":22,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/23\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/23\",\"Id\":23,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/24\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/24\",\"Id\":24,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/25\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/25\",\"Id\":25,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/26\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/26\",\"Id\":26,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/27\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/27\",\"Id\":27,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/28\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/28\",\"Id\":28,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/29\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/29\",\"Id\":29,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/30\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/30\",\"Id\":30,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/31\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/31\",\"Id\":31,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/32\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/32\",\"Id\":32,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/33\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/33\",\"Id\":33,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/34\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/34\",\"Id\":34,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/35\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/35\",\"Id\":35,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/36\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/36\",\"Id\":36,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/37\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/37\",\"Id\":37,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/38\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/38\",\"Id\":38,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/39\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/39\",\"Id\":39,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/40\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/40\",\"Id\":40,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/41\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/41\",\"Id\":41,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/42\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/42\",\"Id\":42,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/43\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/43\",\"Id\":43,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/44\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/44\",\"Id\":44,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/45\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/45\",\"Id\":45,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/46\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/46\",\"Id\":46,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/47\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/47\",\"Id\":47,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/48\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/48\",\"Id\":48,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/49\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/49\",\"Id\":49,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/50\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/50\",\"Id\":50,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/51\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/51\",\"Id\":51,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/52\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/52\",\"Id\":52,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/53\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/53\",\"Id\":53,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/54\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/54\",\"Id\":54,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/55\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/55\",\"Id\":55,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/56\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/56\",\"Id\":56,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/57\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/57\",\"Id\":57,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/58\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/58\",\"Id\":58,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/59\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/59\",\"Id\":59,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/60\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/60\",\"Id\":60,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/61\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/61\",\"Id\":61,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/62\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/62\",\"Id\":62,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/63\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/63\",\"Id\":63,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/64\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/64\",\"Id\":64,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/65\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/65\",\"Id\":65,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/66\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/66\",\"Id\":66,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/67\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/67\",\"Id\":67,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/68\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/68\",\"Id\":68,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/69\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/69\",\"Id\":69,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/70\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/70\",\"Id\":70,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/71\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/71\",\"Id\":71,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/72\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/72\",\"Id\":72,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/73\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/73\",\"Id\":73,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/74\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/74\",\"Id\":74,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/75\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/75\",\"Id\":75,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/76\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/76\",\"Id\":76,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/77\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/77\",\"Id\":77,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/78\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/78\",\"Id\":78,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/79\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/79\",\"Id\":79,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/80\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/80\",\"Id\":80,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/81\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/81\",\"Id\":81,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/82\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/82\",\"Id\":82,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/83\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/83\",\"Id\":83,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/84\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/84\",\"Id\":84,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/85\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/85\",\"Id\":85,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/86\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/86\",\"Id\":86,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/87\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/87\",\"Id\":87,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/88\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/88\",\"Id\":88,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/89\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/89\",\"Id\":89,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/90\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/90\",\"Id\":90,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/91\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/91\",\"Id\":91,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/92\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/92\",\"Id\":92,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/93\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/93\",\"Id\":93,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/94\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/94\",\"Id\":94,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/95\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/95\",\"Id\":95,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/96\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/96\",\"Id\":96,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/97\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/97\",\"Id\":97,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/98\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/98\",\"Id\":98,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/99\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/99\",\"Id\":99,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/100\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/100\",\"Id\":100,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/101\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/101\",\"Id\":101,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/102\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/102\",\"Id\":102,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/103\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/103\",\"Id\":103,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/104\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/104\",\"Id\":104,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/105\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/105\",\"Id\":105,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/106\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/106\",\"Id\":106,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/107\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/107\",\"Id\":107,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/108\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/108\",\"Id\":108,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/109\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/109\",\"Id\":109,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/110\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/110\",\"Id\":110,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/111\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/111\",\"Id\":111,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/112\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/112\",\"Id\":112,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/113\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/113\",\"Id\":113,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/114\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/114\",\"Id\":114,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/115\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/115\",\"Id\":115,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/116\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/116\",\"Id\":116,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/1/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/1\",\"Id\":1,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/2\",\"Id\":2,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/3\",\"Id\":3,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/4\",\"Id\":4,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/5\",\"Id\":5,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/6\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/6\",\"Id\":6,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/7\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/7\",\"Id\":7,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/8\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/8\",\"Id\":8,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/9\",\"Id\":9,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/10\",\"Id\":10,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/11\",\"Id\":11,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/12\",\"Id\":12,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/13\",\"Id\":13,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/14\",\"Id\":14,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/15\",\"Id\":15,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/1/1/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/16\",\"Id\":16,\"Progress\":141,\"State\":0},\"SystemTypeTaskConfig/92/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/1\",\"Id\":1,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/2\",\"Id\":2,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/5\",\"Id\":5,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/6\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/6\",\"Id\":6,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/7\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/7\",\"Id\":7,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/8\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/8\",\"Id\":8,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/9\",\"Id\":9,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/10\",\"Id\":10,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/12\",\"Id\":12,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/16\",\"Id\":16,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/17\",\"Id\":17,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/18\",\"Id\":18,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/95/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/95/1/1\",\"Id\":1,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/99/13/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/99/13/9\",\"Id\":9,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/99/13/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/99/13/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/1/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/1/9\",\"Id\":9,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/1/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/1/10\",\"Id\":10,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/1/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/1/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/2/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/2/9\",\"Id\":9,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/2/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/2/10\",\"Id\":10,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/2/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/2/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/2/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/2/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/3/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/3/2\",\"Id\":2,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/3/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/3/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/3/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/3/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/3/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/3/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/12\",\"Id\":12,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/16\",\"Id\":16,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/17\",\"Id\":17,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/18\",\"Id\":18,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/19\",\"Id\":19,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/20\",\"Id\":20,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/21\",\"Id\":21,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/22\",\"Id\":22,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/23\",\"Id\":23,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/24\",\"Id\":24,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/12\",\"Id\":12,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/16\",\"Id\":16,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/17\",\"Id\":17,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/18\",\"Id\":18,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/19\",\"Id\":19,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/20\",\"Id\":20,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/21\",\"Id\":21,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/22\",\"Id\":22,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/23\",\"Id\":23,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/24\",\"Id\":24,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/12\",\"Id\":12,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/16\",\"Id\":16,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/17\",\"Id\":17,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/18\",\"Id\":18,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/19\",\"Id\":19,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/20\",\"Id\":20,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/21\",\"Id\":21,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/22\",\"Id\":22,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/23\",\"Id\":23,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/24\",\"Id\":24,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/12\",\"Id\":12,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/16\",\"Id\":16,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/17\",\"Id\":17,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/18\",\"Id\":18,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/19\",\"Id\":19,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/20\",\"Id\":20,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/21\",\"Id\":21,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/22\",\"Id\":22,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/23\",\"Id\":23,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/24\",\"Id\":24,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/1\",\"Id\":1,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/2\",\"Id\":2,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/5\",\"Id\":5,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/6\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/6\",\"Id\":6,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/7\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/7\",\"Id\":7,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/8\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/8\",\"Id\":8,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/9\",\"Id\":9,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/10\",\"Id\":10,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/12\",\"Id\":12,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/16\",\"Id\":16,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/17\",\"Id\":17,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/18\",\"Id\":18,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/19\",\"Id\":19,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/20\",\"Id\":20,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/21\",\"Id\":21,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/22\",\"Id\":22,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/23\",\"Id\":23,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/24\",\"Id\":24,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/25\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/25\",\"Id\":25,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/26\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/26\",\"Id\":26,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/27\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/27\",\"Id\":27,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/28\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/28\",\"Id\":28,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/29\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/29\",\"Id\":29,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/30\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/30\",\"Id\":30,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/31\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/31\",\"Id\":31,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/32\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/32\",\"Id\":32,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/33\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/33\",\"Id\":33,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/34\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/34\",\"Id\":34,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/35\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/35\",\"Id\":35,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/36\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/36\",\"Id\":36,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/37\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/37\",\"Id\":37,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/38\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/38\",\"Id\":38,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/39\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/39\",\"Id\":39,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/40\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/40\",\"Id\":40,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/41\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/41\",\"Id\":41,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/42\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/42\",\"Id\":42,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/43\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/43\",\"Id\":43,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/44\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/44\",\"Id\":44,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/45\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/45\",\"Id\":45,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/46\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/46\",\"Id\":46,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/47\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/47\",\"Id\":47,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/48\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/48\",\"Id\":48,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/49\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/49\",\"Id\":49,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/50\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/50\",\"Id\":50,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/51\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/51\",\"Id\":51,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/52\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/52\",\"Id\":52,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/53\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/53\",\"Id\":53,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/54\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/54\",\"Id\":54,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/55\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/55\",\"Id\":55,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/56\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/56\",\"Id\":56,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/57\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/57\",\"Id\":57,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/58\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/58\",\"Id\":58,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/59\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/59\",\"Id\":59,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/60\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/60\",\"Id\":60,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/61\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/61\",\"Id\":61,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/62\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/62\",\"Id\":62,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/63\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/63\",\"Id\":63,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/64\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/64\",\"Id\":64,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/65\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/65\",\"Id\":65,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/66\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/66\",\"Id\":66,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/67\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/67\",\"Id\":67,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/68\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/68\",\"Id\":68,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/69\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/69\",\"Id\":69,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/70\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/70\",\"Id\":70,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/71\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/71\",\"Id\":71,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/1\",\"Id\":1,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/2\",\"Id\":2,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/5\",\"Id\":5,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/6\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/6\",\"Id\":6,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/7\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/7\",\"Id\":7,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/8\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/8\",\"Id\":8,\"Progress\":0,\"State\":0}},\"Claims\":[\"new-role:starter-items:v1\",\"country-war:1:cleanup:3\",\"country-war:2:cleanup:3\",\"novice-gift:1\",\"novice-gift:2\",\"novice-gift:3\",\"task:AchievementTaskConfig/1\"],\"YaochiGoddessDrops\":{},\"OpenSystems\":[1054,1143,277,558,247,424,468,958,1099,714,655,677,274,723,854,878,955,742,1091,1092,642,645,657,696,733,910,650,686,643,685,226,602],\"CancelledSpecialAttributes\":[],\"Counters\":{\"ascension:extra-level\":0,\"stronger:treasure:world-journey-start:lo\":0,\"stronger:treasure:world-journey-start:hi\":0,\"stronger:treasure:world-journey-until:lo\":0,\"stronger:treasure:world-journey-until:hi\":0,\"heaven-trial:day\":20261218,\"heaven-trial:success\":0,\"heaven-trial:resets\":0,\"client-setting:256\":1,\"client-setting:231\":1,\"level-system:230:1\":1,\"client-setting:46\":1105,\"client-setting:207\":0,\"client-setting:237\":1797557201,\"client-setting:238\":0,\"client-setting:250\":0,\"client-setting:251\":0,\"client-setting:252\":0,\"client-setting:270\":0,\"client-setting:272\":0,\"client-setting:328\":0,\"client-setting:247\":0,\"boss-reminder:26611:26611:780001\":1,\"boss-reminder:26612:26612:780002\":1,\"boss-reminder:26613:26613:780003\":1,\"boss-reminder:26614:26614:780004\":1,\"boss-reminder:302001:302001:39104\":1,\"boss-reminder:302002:302002:39105\":1,\"boss-reminder:302002:302002:39106\":1,\"client-setting:347\":0,\"recycle:auto\":1},\"Attributes\":{},\"BaseCritChance\":1000.0,\"Buffs\":{},\"Privileges\":{\"5\":{\"Id\":5,\"EndTime\":1955237415.0,\"Count\":0},\"7\":{\"Id\":7,\"EndTime\":1955237416.0,\"Count\":0},\"391\":{\"Id\":391,\"EndTime\":2270597417.0,\"Count\":0}},\"Skills\":{\"1\":{\"Index\":1,\"Level\":1,\"IsGod\":0}},\"RebirthLevel\":0,\"ExtraRebirthLevel\":0,\"ExtraLevel\":0,\"Recharge\":{\"ItemDayStamp\":0,\"DayItemAmount\":0,\"TotalItemAmount\":0,\"CardDayStamp\":0,\"DayCardAmount\":0,\"DayGoldShoppingAmount\":0,\"GoldShoppingDayStamp\":0,\"TotalCardAmount\":0,\"RealClaimDay\":0,\"RealBackfillPaidAmount\":0,\"NormalFirstPurchases\":[],\"GoldFirstPurchases\":[],\"PurchaseSequence\":0,\"LastPurchaseKey\":\"\",\"NormalLimitGifts\":{}},\"Activities\":{\"Progress\":{\"63:1\":141,\"63:2\":141,\"63:3\":141,\"63:4\":141,\"63:5\":141,\"63:6\":141,\"63:7\":141,\"63:8\":141,\"63:9\":141,\"63:10\":141,\"63:11\":141,\"63:12\":141,\"64:1\":0,\"64:2\":0,\"64:3\":0,\"64:4\":0,\"64:5\":0,\"64:6\":0,\"64:7\":0,\"64:8\":0,\"64:9\":0,\"64:10\":0,\"64:11\":0,\"64:12\":0,\"1221:1\":0,\"1221:2\":0,\"1221:3\":0,\"1221:4\":0,\"1221:5\":0,\"1221:6\":0,\"1221:7\":0,\"1221:8\":0,\"1221:9\":0,\"1221:10\":0,\"62:1\":0,\"62:2\":0,\"62:3\":0,\"62:4\":0,\"62:5\":0},\"Claimed\":[],\"OnlineSeconds\":270,\"SevenDayOpened\":true,\"SevenDayUnlocked\":false,\"SevenDayOnline\":[270,0,0,0,0,0,0],\"SevenDayDigits\":[-1,-1,-1,-1,-1,-1,-1],\"SevenDayFinalClaimed\":false},\"RedPackets\":{\"DayKey\":20261218,\"Pending\":0,\"DailyOpened\":0,\"TotalOpened\":0,\"LifetimeOpened\":0,\"RewardGroup\":1,\"FirstFlags\":0,\"SecondFlags\":0,\"CompletedGroups\":0,\"LostCount\":0,\"AutoOpened\":0,\"LastOpenSequence\":0,\"RecentOpens\":[]},\"FlyingSword\":{\"Unlocked\":false,\"Level\":0,\"Experience\":0,\"SelfBallExperience\":0,\"OverflowExperience\":0,\"AwardedLevels\":[],\"Day\":20261218,\"SelfClaimedExperience\":0,\"AutoClaimedExperience\":0,\"ExperienceRemainder\":0,\"SwordDanceEndAt\":0,\"ZhanPoLevel\":0,\"SelfBallCapacityBonus\":0,\"GuildBallCapacityBonus\":0,\"Adventure\":{\"Slots\":{\"1\":{\"Id\":1,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"2\":{\"Id\":2,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"3\":{\"Id\":3,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"4\":{\"Id\":4,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"5\":{\"Id\":5,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"6\":{\"Id\":6,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"7\":{\"Id\":7,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"8\":{\"Id\":8,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"9\":{\"Id\":9,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"10\":{\"Id\":10,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"11\":{\"Id\":11,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"12\":{\"Id\":12,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"13\":{\"Id\":13,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"14\":{\"Id\":14,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"15\":{\"Id\":15,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"16\":{\"Id\":16,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"17\":{\"Id\":17,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"18\":{\"Id\":18,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"19\":{\"Id\":19,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"20\":{\"Id\":20,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"21\":{\"Id\":21,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"22\":{\"Id\":22,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"23\":{\"Id\":23,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"24\":{\"Id\":24,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]}},\"PaidRefreshCount\":0,\"LastTrainingAtUnixSeconds\":1797557439,\"TrainingExperienceRemainder\":0,\"LevelRewardBaseline\":0,\"Growth\":{}}},\"RedPacketActivities\":{\"Day\":20261218,\"LastRealLoginDay\":1,\"LoginDays\":1,\"OnlineSeconds\":270,\"LoginClaimed\":[],\"OnlineLoginClaimed\":[],\"DrawTurn\":1,\"DrawCount\":0,\"DrawRecord\":0,\"PendingDrawIndex\":0,\"DrawDailyClaimed\":false,\"BossTotalScore\":0,\"BossDailyScore\":0,\"BossTotalClaimed\":[],\"BossTotalSecondClaimed\":[],\"BossDailyClaimed\":[],\"BossDailySecondClaimed\":[],\"MainlandClaimed\":[]},\"MarkSix\":{\"CurrentDraw\":12,\"BetEndAt\":1797637800,\"Periods\":{\"12\":{\"ExtraTickets\":0,\"Bets\":[],\"RealRecharge\":0,\"RechargeClaimed\":false,\"PrizeClaimed\":false}},\"ContributionTotal\":0,\"LastPublicOperation\":\"\"},\"FlippingFun\":{\"Round\":0,\"Points\":[0,0,0,0,0,0,0,0,0],\"Deck\":[],\"Guaranteed\":false,\"Settled\":false,\"AwaitingSettlement\":false,\"Blessing\":0,\"RewardId\":0,\"LastPublicOperation\":\"\"},\"FiveElementsGift\":{\"Groups\":{}},\"FortuneSign\":{\"Round\":1,\"SelectedBigAward\":1,\"DayStamp\":0,\"TodayLiteralUsed\":false,\"TodayPracticalUsed\":false,\"AwardIndexes\":[],\"LiteralResultRound\":0,\"LiteralResultIndexes\":[],\"PracticalResultRound\":0,\"PracticalResultIndexes\":[]},\"Collection\":{\"AcquiredItems\":[],\"ClaimedSuits\":[],\"ClaimedMaps\":[]},\"Sponsor\":{\"Active\":[]},\"SubJob\":0,\"GrowthPills\":{},\"PermanentItems\":{\"Uses\":{},\"Rolls\":[]},\"Dress\":{\"Activated\":{\"216\":{\"Id\":216,\"Level\":1,\"ActivatedAt\":1797557423,\"ExpiresAt\":0},\"259\":{\"Id\":259,\"Level\":1,\"ActivatedAt\":1797557424,\"ExpiresAt\":0}},\"PermanentActivatedIds\":[216,259],\"AcquiredIds\":[216,259],\"WornByPosition\":{\"1\":216,\"2\":259},\"Growth\":{\"216\":{},\"259\":{}},\"SwordState\":0},\"Titles\":{\"Activated\":{},\"PermanentActivatedIds\":[],\"AcquiredIds\":[],\"WornTitleId\":0,\"ChatTitleId\":0,\"Growth\":{}},\"DragonDungeons\":{\"Day\":20261218,\"DharmaUsed\":0,\"DharmaRewardRounds\":0,\"DharmaRetroactiveGranted\":[],\"SoulUsed\":0,\"SoulFreeAttemptsUsed\":[],\"SoulCleared\":[],\"SoulSweepUnlocked\":[],\"Active\":null},\"AscensionRoad\":{\"Progress\":{},\"ProgressDay\":20261218,\"PreviousDayProgress\":{},\"SweepDay\":0,\"SweepsUsed\":0,\"FailCount\":0,\"CooldownUntilUnixMilliseconds\":0,\"Challenge\":null},\"PlatformRewards\":{\"Claims\":{}},\"AutoPlay\":{\"Maps\":[],\"TargetType\":0,\"Values\":{\"9\":0,\"3\":0,\"4\":0},\"AutoPlayMaps\":{},\"Settings\":{},\"OfflineMaps\":[],\"MainTask\":0,\"FirstClick\":0,\"OfflineChangeTime\":3600},\"OfflineHangup\":{\"Items\":[],\"Currencies\":[],\"AccumulatedSeconds\":0,\"StartedAtUnixSeconds\":0,\"BatchId\":\"\",\"Paused\":false,\"PauseReason\":\"\",\"RecycledCount\":0,\"SmeltedCount\":0},\"Mail\":{\"NextUid\":1,\"Mails\":[],\"DeliveryKeys\":[]},\"CountryWarPass\":{\"Season\":3,\"Story\":1,\"Round\":1,\"PassCycle\":1,\"PassStartTime\":1795449600,\"Level\":1,\"Experience\":0,\"EndTime\":1798041600,\"FreeClaimed\":[],\"DayFlagDay\":20261218,\"DayFlag\":0,\"TaskDay\":20261218,\"LoginDays\":[20261218],\"RealRechargeAtStart\":0},\"FirstAchievements\":{\"Achieved\":[],\"Winners\":[],\"Claimed\":[],\"LastPublicOperation\":\"\"},\"CountryWar\":{\"Season\":3,\"Story\":0,\"Camp\":0,\"Guide\":0,\"GiftMask\":0,\"PositionClaimed\":false,\"PositionDay\":0,\"NpcClaimed\":false,\"FirstClaimed\":[],\"TransferUntil\":0,\"Events\":[],\"Projections\":[]},\"PkMode\":2}',1797557197,1797557200,1797557482),(5,6,5,1,0,'閸曞洤锛?711',1,0,1,7003,50003,330,332,0,91741,91741,100,100,0,'{\"Version\":2,\"Revision\":0,\"NextItemUid\":20971549,\"BagCapacity\":240,\"MedicineCooldownUntil\":0,\"Items\":[{\"Uid\":20971521,\"ItemId\":300001,\"Count\":51,\"Index\":1,\"BagType\":2,\"EquipSlot\":-1,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971522,\"ItemId\":300002,\"Count\":51,\"Index\":2,\"BagType\":2,\"EquipSlot\":-1,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971523,\"ItemId\":1000001,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":0,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971524,\"ItemId\":1000002,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":2,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971525,\"ItemId\":1000003,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":1,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971526,\"ItemId\":1000004,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":3,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971527,\"ItemId\":1000005,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":4,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971528,\"ItemId\":1000006,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":6,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971529,\"ItemId\":1000007,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":8,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971530,\"ItemId\":1000008,\"Count\":1,\"Index\":-1,\"BagType\":1,\"EquipSlot\":9,\"Bind\":false,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971531,\"ItemId\":2000201,\"Count\":1,\"Index\":1,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971532,\"ItemId\":300038,\"Count\":1,\"Index\":2,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971533,\"ItemId\":382071,\"Count\":1,\"Index\":3,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971534,\"ItemId\":381445,\"Count\":1,\"Index\":4,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971535,\"ItemId\":12022,\"Count\":1,\"Index\":5,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971536,\"ItemId\":1260031,\"Count\":1,\"Index\":6,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971537,\"ItemId\":280308,\"Count\":1,\"Index\":7,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971538,\"ItemId\":641001,\"Count\":1,\"Index\":8,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971539,\"ItemId\":10709,\"Count\":1,\"Index\":9,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971540,\"ItemId\":270339,\"Count\":1,\"Index\":10,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971541,\"ItemId\":119101,\"Count\":1,\"Index\":11,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971542,\"ItemId\":119107,\"Count\":1,\"Index\":12,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971543,\"ItemId\":270351,\"Count\":1,\"Index\":13,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971544,\"ItemId\":272002,\"Count\":1,\"Index\":14,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971545,\"ItemId\":270085,\"Count\":12,\"Index\":15,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971546,\"ItemId\":300014,\"Count\":12,\"Index\":16,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971547,\"ItemId\":283002,\"Count\":10,\"Index\":17,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}},{\"Uid\":20971548,\"ItemId\":292001,\"Count\":10,\"Index\":18,\"BagType\":1,\"EquipSlot\":-1,\"Bind\":true,\"CountryWarSeason\":0,\"WhiteStar\":0,\"GoldStar\":0,\"Attributes\":{}}],\"Currencies\":[{\"Type\":33,\"Amount\":252300},{\"Type\":1,\"Amount\":42000}],\"Tasks\":{\"AchievementTaskConfig/1\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/1\",\"Id\":100001,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/2\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/2\",\"Id\":100002,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/3\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/3\",\"Id\":100003,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/5\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/5\",\"Id\":100005,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/10\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/10\",\"Id\":100010,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/82\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/82\",\"Id\":250001,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/83\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/83\",\"Id\":250002,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/84\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/84\",\"Id\":250003,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/85\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/85\",\"Id\":250004,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/86\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/86\",\"Id\":250005,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/87\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/87\",\"Id\":250006,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/88\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/88\",\"Id\":250007,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/89\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/89\",\"Id\":250008,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/90\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/90\",\"Id\":250009,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/91\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/91\",\"Id\":250010,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/92\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/92\",\"Id\":250011,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/93\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/93\",\"Id\":250012,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/94\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/94\",\"Id\":250013,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/95\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/95\",\"Id\":250014,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/96\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/96\",\"Id\":250015,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/97\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/97\",\"Id\":250016,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/98\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/98\",\"Id\":250017,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/99\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/99\",\"Id\":250018,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/100\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/100\",\"Id\":250019,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/101\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/101\",\"Id\":250020,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/102\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/102\",\"Id\":250021,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/103\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/103\",\"Id\":250022,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/104\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/104\",\"Id\":250023,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/105\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/105\",\"Id\":250024,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/106\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/106\",\"Id\":250025,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/107\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/107\",\"Id\":250026,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/108\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/108\",\"Id\":250027,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/109\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/109\",\"Id\":240001,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/133\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/133\",\"Id\":280001,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/135\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/135\",\"Id\":290002,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/138\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/138\",\"Id\":300001,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/139\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/139\",\"Id\":300002,\"Progress\":0,\"State\":0},\"AchievementTaskConfig/140\":{\"Family\":\"achievement\",\"Key\":\"AchievementTaskConfig/140\",\"Id\":300003,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/1\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/1\",\"Id\":1,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/2\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/2\",\"Id\":2,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/3\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/4\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/5\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/5\",\"Id\":5,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/6\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/6\",\"Id\":6,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/7\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/7\",\"Id\":7,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/8\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/8\",\"Id\":8,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/9\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/9\",\"Id\":9,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/10\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/10\",\"Id\":10,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/11\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/12\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/12\",\"Id\":12,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/13\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/14\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/15\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/16\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/16\",\"Id\":16,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/17\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/17\",\"Id\":17,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/18\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/18\",\"Id\":18,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/19\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/19\",\"Id\":19,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/20\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/20\",\"Id\":20,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/21\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/21\",\"Id\":21,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/22\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/22\",\"Id\":22,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/23\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/23\",\"Id\":23,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/24\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/24\",\"Id\":24,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/25\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/25\",\"Id\":25,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/26\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/26\",\"Id\":26,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/27\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/27\",\"Id\":27,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/28\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/28\",\"Id\":28,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/29\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/29\",\"Id\":29,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/30\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/30\",\"Id\":30,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/31\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/31\",\"Id\":31,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/32\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/32\",\"Id\":32,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/33\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/33\",\"Id\":33,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/34\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/34\",\"Id\":34,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/35\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/35\",\"Id\":35,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/36\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/36\",\"Id\":36,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/37\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/37\",\"Id\":37,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/38\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/38\",\"Id\":38,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/39\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/39\",\"Id\":39,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/40\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/40\",\"Id\":40,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/41\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/41\",\"Id\":41,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/42\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/42\",\"Id\":42,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/43\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/43\",\"Id\":43,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/44\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/44\",\"Id\":44,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/45\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/45\",\"Id\":45,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/46\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/46\",\"Id\":46,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/47\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/47\",\"Id\":47,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/48\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/48\",\"Id\":48,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/49\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/49\",\"Id\":49,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/50\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/50\",\"Id\":50,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/51\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/51\",\"Id\":51,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/52\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/52\",\"Id\":52,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/53\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/53\",\"Id\":53,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/54\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/54\",\"Id\":54,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/55\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/55\",\"Id\":55,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/56\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/56\",\"Id\":56,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/57\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/57\",\"Id\":57,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/58\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/58\",\"Id\":58,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/59\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/59\",\"Id\":59,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/60\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/60\",\"Id\":60,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/61\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/61\",\"Id\":61,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/62\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/62\",\"Id\":62,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/63\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/63\",\"Id\":63,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/64\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/64\",\"Id\":64,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/65\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/65\",\"Id\":65,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/66\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/66\",\"Id\":66,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/67\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/67\",\"Id\":67,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/68\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/68\",\"Id\":68,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/69\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/69\",\"Id\":69,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/70\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/70\",\"Id\":70,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/71\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/71\",\"Id\":71,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/72\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/72\",\"Id\":72,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/73\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/73\",\"Id\":73,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/74\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/74\",\"Id\":74,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/75\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/75\",\"Id\":75,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/76\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/76\",\"Id\":76,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/77\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/77\",\"Id\":77,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/78\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/78\",\"Id\":78,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/79\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/79\",\"Id\":79,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/80\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/80\",\"Id\":80,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/81\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/81\",\"Id\":81,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/82\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/82\",\"Id\":82,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/83\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/83\",\"Id\":83,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/84\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/84\",\"Id\":84,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/85\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/85\",\"Id\":85,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/86\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/86\",\"Id\":86,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/87\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/87\",\"Id\":87,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/88\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/88\",\"Id\":88,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/89\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/89\",\"Id\":89,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/90\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/90\",\"Id\":90,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/91\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/91\",\"Id\":91,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/92\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/92\",\"Id\":92,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/93\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/93\",\"Id\":93,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/94\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/94\",\"Id\":94,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/95\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/95\",\"Id\":95,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/96\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/96\",\"Id\":96,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/97\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/97\",\"Id\":97,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/98\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/98\",\"Id\":98,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/99\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/99\",\"Id\":99,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/100\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/100\",\"Id\":100,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/101\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/101\",\"Id\":101,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/102\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/102\",\"Id\":102,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/103\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/103\",\"Id\":103,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/104\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/104\",\"Id\":104,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/105\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/105\",\"Id\":105,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/106\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/106\",\"Id\":106,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/107\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/107\",\"Id\":107,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/108\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/108\",\"Id\":108,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/109\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/109\",\"Id\":109,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/110\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/110\",\"Id\":110,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/111\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/111\",\"Id\":111,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/112\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/112\",\"Id\":112,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/113\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/113\",\"Id\":113,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/114\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/114\",\"Id\":114,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/115\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/115\",\"Id\":115,\"Progress\":0,\"State\":0},\"GodsTransformTaskConfig/116\":{\"Family\":\"main\",\"Key\":\"GodsTransformTaskConfig/116\",\"Id\":116,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/1/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/1\",\"Id\":1,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/2\",\"Id\":2,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/3\",\"Id\":3,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/4\",\"Id\":4,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/5\",\"Id\":5,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/6\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/6\",\"Id\":6,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/7\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/7\",\"Id\":7,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/8\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/8\",\"Id\":8,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/9\",\"Id\":9,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/10\",\"Id\":10,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/11\",\"Id\":11,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/12\",\"Id\":12,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/13\",\"Id\":13,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/14\",\"Id\":14,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/15\",\"Id\":15,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/1/1/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/1/1/16\",\"Id\":16,\"Progress\":1,\"State\":0},\"SystemTypeTaskConfig/92/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/1\",\"Id\":1,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/2\",\"Id\":2,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/5\",\"Id\":5,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/6\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/6\",\"Id\":6,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/7\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/7\",\"Id\":7,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/8\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/8\",\"Id\":8,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/9\",\"Id\":9,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/10\",\"Id\":10,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/12\",\"Id\":12,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/16\",\"Id\":16,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/17\",\"Id\":17,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/92/1/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/92/1/18\",\"Id\":18,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/95/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/95/1/1\",\"Id\":1,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/99/13/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/99/13/9\",\"Id\":9,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/99/13/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/99/13/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/1/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/1/9\",\"Id\":9,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/1/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/1/10\",\"Id\":10,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/1/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/1/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/2/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/2/9\",\"Id\":9,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/2/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/2/10\",\"Id\":10,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/2/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/2/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/2/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/2/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/3/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/3/2\",\"Id\":2,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/3/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/3/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/3/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/3/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/3/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/3/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/12\",\"Id\":12,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/16\",\"Id\":16,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/17\",\"Id\":17,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/18\",\"Id\":18,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/19\",\"Id\":19,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/20\",\"Id\":20,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/21\",\"Id\":21,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/22\",\"Id\":22,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/23\",\"Id\":23,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/10/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/10/24\",\"Id\":24,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/12\",\"Id\":12,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/16\",\"Id\":16,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/17\",\"Id\":17,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/18\",\"Id\":18,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/19\",\"Id\":19,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/20\",\"Id\":20,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/21\",\"Id\":21,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/22\",\"Id\":22,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/23\",\"Id\":23,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/11/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/11/24\",\"Id\":24,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/12\",\"Id\":12,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/16\",\"Id\":16,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/17\",\"Id\":17,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/18\",\"Id\":18,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/19\",\"Id\":19,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/20\",\"Id\":20,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/21\",\"Id\":21,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/22\",\"Id\":22,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/23\",\"Id\":23,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/12/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/12/24\",\"Id\":24,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/12\",\"Id\":12,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/16\",\"Id\":16,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/17\",\"Id\":17,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/18\",\"Id\":18,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/19\",\"Id\":19,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/20\",\"Id\":20,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/21\",\"Id\":21,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/22\",\"Id\":22,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/23\",\"Id\":23,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/100/13/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/100/13/24\",\"Id\":24,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/1\",\"Id\":1,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/2\",\"Id\":2,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/5\",\"Id\":5,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/6\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/6\",\"Id\":6,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/7\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/7\",\"Id\":7,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/8\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/8\",\"Id\":8,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/9\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/9\",\"Id\":9,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/10\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/10\",\"Id\":10,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/11\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/11\",\"Id\":11,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/12\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/12\",\"Id\":12,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/13\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/13\",\"Id\":13,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/14\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/14\",\"Id\":14,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/15\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/15\",\"Id\":15,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/16\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/16\",\"Id\":16,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/17\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/17\",\"Id\":17,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/18\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/18\",\"Id\":18,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/19\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/19\",\"Id\":19,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/20\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/20\",\"Id\":20,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/21\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/21\",\"Id\":21,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/22\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/22\",\"Id\":22,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/23\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/23\",\"Id\":23,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/24\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/24\",\"Id\":24,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/25\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/25\",\"Id\":25,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/26\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/26\",\"Id\":26,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/27\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/27\",\"Id\":27,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/28\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/28\",\"Id\":28,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/29\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/29\",\"Id\":29,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/30\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/30\",\"Id\":30,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/31\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/31\",\"Id\":31,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/32\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/32\",\"Id\":32,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/33\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/33\",\"Id\":33,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/34\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/34\",\"Id\":34,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/35\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/35\",\"Id\":35,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/36\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/36\",\"Id\":36,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/37\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/37\",\"Id\":37,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/38\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/38\",\"Id\":38,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/39\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/39\",\"Id\":39,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/40\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/40\",\"Id\":40,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/41\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/41\",\"Id\":41,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/42\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/42\",\"Id\":42,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/43\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/43\",\"Id\":43,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/44\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/44\",\"Id\":44,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/45\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/45\",\"Id\":45,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/46\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/46\",\"Id\":46,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/47\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/47\",\"Id\":47,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/48\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/48\",\"Id\":48,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/49\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/49\",\"Id\":49,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/50\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/50\",\"Id\":50,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/51\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/51\",\"Id\":51,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/52\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/52\",\"Id\":52,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/53\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/53\",\"Id\":53,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/54\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/54\",\"Id\":54,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/55\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/55\",\"Id\":55,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/56\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/56\",\"Id\":56,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/57\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/57\",\"Id\":57,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/58\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/58\",\"Id\":58,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/59\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/59\",\"Id\":59,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/60\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/60\",\"Id\":60,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/61\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/61\",\"Id\":61,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/62\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/62\",\"Id\":62,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/63\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/63\",\"Id\":63,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/64\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/64\",\"Id\":64,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/65\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/65\",\"Id\":65,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/66\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/66\",\"Id\":66,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/67\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/67\",\"Id\":67,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/68\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/68\",\"Id\":68,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/69\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/69\",\"Id\":69,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/70\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/70\",\"Id\":70,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/121/1/71\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/121/1/71\",\"Id\":71,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/1\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/1\",\"Id\":1,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/2\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/2\",\"Id\":2,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/3\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/3\",\"Id\":3,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/4\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/4\",\"Id\":4,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/5\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/5\",\"Id\":5,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/6\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/6\",\"Id\":6,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/7\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/7\",\"Id\":7,\"Progress\":0,\"State\":0},\"SystemTypeTaskConfig/122/1/8\":{\"Family\":\"system\",\"Key\":\"SystemTypeTaskConfig/122/1/8\",\"Id\":8,\"Progress\":0,\"State\":0}},\"Claims\":[\"new-role:starter-items:v1\",\"country-war:1:cleanup:5\",\"country-war:2:cleanup:5\"],\"YaochiGoddessDrops\":{},\"OpenSystems\":[1054,1143,277,558,247,424,468,958,1099,714,655,677,274,723,854,878,955,742,1091,1092,642,645,657,696,733,910,658,650,686,601],\"CancelledSpecialAttributes\":[],\"Counters\":{\"ascension:extra-level\":0,\"stronger:treasure:world-journey-start:lo\":0,\"stronger:treasure:world-journey-start:hi\":0,\"stronger:treasure:world-journey-until:lo\":0,\"stronger:treasure:world-journey-until:hi\":0,\"heaven-trial:day\":20261218,\"heaven-trial:success\":0,\"heaven-trial:resets\":0,\"client-setting:256\":1,\"client-setting:231\":1,\"level-system:230:1\":1,\"client-setting:46\":1105,\"client-setting:207\":0,\"client-setting:237\":1797558849,\"client-setting:238\":0,\"client-setting:250\":0,\"client-setting:251\":0,\"client-setting:252\":0,\"client-setting:270\":0,\"client-setting:272\":0,\"client-setting:328\":0,\"client-setting:247\":0,\"boss-reminder:26611:26611:780001\":1,\"boss-reminder:26612:26612:780002\":1,\"boss-reminder:26613:26613:780003\":1,\"boss-reminder:26614:26614:780004\":1,\"boss-reminder:302001:302001:39104\":1,\"boss-reminder:302002:302002:39105\":1,\"boss-reminder:302002:302002:39106\":1,\"client-setting:347\":0},\"Attributes\":{},\"BaseCritChance\":1000.0,\"Buffs\":{},\"Privileges\":{},\"Skills\":{},\"RebirthLevel\":0,\"ExtraRebirthLevel\":0,\"ExtraLevel\":0,\"Recharge\":{\"ItemDayStamp\":0,\"DayItemAmount\":0,\"TotalItemAmount\":0,\"CardDayStamp\":20261218,\"DayCardAmount\":44000,\"DayGoldShoppingAmount\":44000,\"GoldShoppingDayStamp\":20261218,\"TotalCardAmount\":44000,\"RealClaimDay\":0,\"RealBackfillPaidAmount\":0,\"NormalFirstPurchases\":[],\"GoldFirstPurchases\":[1],\"PurchaseSequence\":4,\"LastPurchaseKey\":\"244da9ed95e24a8996f9a0ca72cfa4a5\",\"NormalLimitGifts\":{},\"AddUpBought\":{\"51\":[1]},\"AddUpClaimed\":{\"51\":[1]},\"TenfoldRechargeIds\":[1],\"TokenFirstPurchases\":[1]},\"Activities\":{\"Progress\":{\"63:1\":1,\"63:2\":1,\"63:3\":1,\"63:4\":1,\"63:5\":1,\"63:6\":1,\"63:7\":1,\"63:8\":1,\"63:9\":1,\"63:10\":1,\"63:11\":1,\"63:12\":1,\"64:1\":0,\"64:2\":0,\"64:3\":0,\"64:4\":0,\"64:5\":0,\"64:6\":0,\"64:7\":0,\"64:8\":0,\"64:9\":0,\"64:10\":0,\"64:11\":0,\"64:12\":0,\"1221:1\":0,\"1221:2\":0,\"1221:3\":0,\"1221:4\":0,\"1221:5\":0,\"1221:6\":0,\"1221:7\":0,\"1221:8\":0,\"1221:9\":0,\"1221:10\":0,\"62:1\":0,\"62:2\":0,\"62:3\":0,\"62:4\":0,\"62:5\":0},\"Claimed\":[],\"OnlineSeconds\":1676,\"SevenDayOpened\":true,\"SevenDayUnlocked\":false,\"SevenDayOnline\":[1676,0,0,0,0,0,0],\"SevenDayDigits\":[-1,-1,-1,-1,-1,-1,-1],\"SevenDayFinalClaimed\":false},\"RedPackets\":{\"DayKey\":20261218,\"Pending\":0,\"DailyOpened\":0,\"TotalOpened\":0,\"LifetimeOpened\":0,\"RewardGroup\":1,\"FirstFlags\":0,\"SecondFlags\":0,\"CompletedGroups\":0,\"LostCount\":0,\"AutoOpened\":0,\"LastOpenSequence\":0,\"RecentOpens\":[]},\"FlyingSword\":{\"Unlocked\":false,\"Level\":0,\"Experience\":0,\"SelfBallExperience\":0,\"OverflowExperience\":0,\"AwardedLevels\":[],\"Day\":20261218,\"SelfClaimedExperience\":0,\"AutoClaimedExperience\":0,\"ExperienceRemainder\":0,\"SwordDanceEndAt\":0,\"ZhanPoLevel\":0,\"SelfBallCapacityBonus\":0,\"GuildBallCapacityBonus\":0,\"Adventure\":{\"Slots\":{\"1\":{\"Id\":1,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"2\":{\"Id\":2,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"3\":{\"Id\":3,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"4\":{\"Id\":4,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"5\":{\"Id\":5,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"6\":{\"Id\":6,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"7\":{\"Id\":7,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"8\":{\"Id\":8,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"9\":{\"Id\":9,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"10\":{\"Id\":10,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"11\":{\"Id\":11,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"12\":{\"Id\":12,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"13\":{\"Id\":13,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"14\":{\"Id\":14,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"15\":{\"Id\":15,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"16\":{\"Id\":16,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"17\":{\"Id\":17,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"18\":{\"Id\":18,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"19\":{\"Id\":19,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[1.0],\"Candidates\":[]},\"20\":{\"Id\":20,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"21\":{\"Id\":21,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"22\":{\"Id\":22,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"23\":{\"Id\":23,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]},\"24\":{\"Id\":24,\"Unlocked\":false,\"LibId\":0,\"DrawCount\":0,\"TaskProgress\":[0.0],\"Candidates\":[]}},\"PaidRefreshCount\":0,\"LastTrainingAtUnixSeconds\":1797560519,\"TrainingExperienceRemainder\":0,\"LevelRewardBaseline\":0,\"Growth\":{}}},\"RedPacketActivities\":{\"Day\":20261218,\"LastRealLoginDay\":1,\"LoginDays\":1,\"OnlineSeconds\":1676,\"LoginClaimed\":[],\"OnlineLoginClaimed\":[],\"DrawTurn\":1,\"DrawCount\":0,\"DrawRecord\":0,\"PendingDrawIndex\":0,\"DrawDailyClaimed\":false,\"BossTotalScore\":0,\"BossDailyScore\":0,\"BossTotalClaimed\":[],\"BossTotalSecondClaimed\":[],\"BossDailyClaimed\":[],\"BossDailySecondClaimed\":[],\"MainlandClaimed\":[]},\"MarkSix\":{\"CurrentDraw\":12,\"BetEndAt\":1797637800,\"Periods\":{\"12\":{\"ExtraTickets\":0,\"Bets\":[],\"RealRecharge\":44000,\"RechargeClaimed\":false,\"PrizeClaimed\":false}},\"ContributionTotal\":0,\"LastPublicOperation\":\"\"},\"FlippingFun\":{\"Round\":0,\"Points\":[0,0,0,0,0,0,0,0,0],\"Deck\":[],\"Guaranteed\":false,\"Settled\":false,\"AwaitingSettlement\":false,\"Blessing\":0,\"RewardId\":0,\"LastPublicOperation\":\"\"},\"FiveElementsGift\":{\"Groups\":{}},\"FortuneSign\":{\"Round\":1,\"SelectedBigAward\":1,\"DayStamp\":0,\"TodayLiteralUsed\":false,\"TodayPracticalUsed\":false,\"AwardIndexes\":[],\"LiteralResultRound\":0,\"LiteralResultIndexes\":[],\"PracticalResultRound\":0,\"PracticalResultIndexes\":[]},\"Collection\":{\"AcquiredItems\":[],\"ClaimedSuits\":[],\"ClaimedMaps\":[]},\"Sponsor\":{\"Active\":[]},\"SubJob\":0,\"GrowthPills\":{},\"PermanentItems\":{\"Uses\":{},\"Rolls\":[]},\"Dress\":{\"Activated\":{},\"PermanentActivatedIds\":[],\"AcquiredIds\":[],\"WornByPosition\":{},\"Growth\":{},\"SwordState\":0},\"Titles\":{\"Activated\":{},\"PermanentActivatedIds\":[],\"AcquiredIds\":[],\"WornTitleId\":0,\"ChatTitleId\":0,\"Growth\":{}},\"DragonDungeons\":{\"Day\":20261218,\"DharmaUsed\":0,\"DharmaRewardRounds\":0,\"DharmaRetroactiveGranted\":[],\"SoulUsed\":0,\"SoulFreeAttemptsUsed\":[],\"SoulCleared\":[],\"SoulSweepUnlocked\":[],\"Active\":null},\"AscensionRoad\":{\"Progress\":{},\"ProgressDay\":20261218,\"PreviousDayProgress\":{},\"SweepDay\":0,\"SweepsUsed\":0,\"FailCount\":0,\"CooldownUntilUnixMilliseconds\":0,\"Challenge\":null},\"PlatformRewards\":{\"Claims\":{}},\"AutoPlay\":{\"Maps\":[],\"TargetType\":0,\"Values\":{\"9\":0,\"3\":0,\"4\":0},\"AutoPlayMaps\":{},\"Settings\":{},\"OfflineMaps\":[],\"MainTask\":0,\"FirstClick\":0,\"OfflineChangeTime\":3600},\"OfflineHangup\":{\"Items\":[],\"Currencies\":[],\"AccumulatedSeconds\":0,\"StartedAtUnixSeconds\":0,\"BatchId\":\"\",\"Paused\":false,\"PauseReason\":\"\",\"RecycledCount\":0,\"SmeltedCount\":0},\"Mail\":{\"NextUid\":1,\"Mails\":[],\"DeliveryKeys\":[]},\"CountryWarPass\":{\"Season\":3,\"Story\":1,\"Round\":1,\"PassCycle\":1,\"PassStartTime\":1795449600,\"Level\":1,\"Experience\":0,\"EndTime\":1798041600,\"FreeClaimed\":[],\"DayFlagDay\":20261218,\"DayFlag\":0,\"TaskDay\":20261218,\"LoginDays\":[20261218],\"RealRechargeAtStart\":0},\"FirstAchievements\":{\"Achieved\":[],\"Winners\":[],\"Claimed\":[],\"LastPublicOperation\":\"\"},\"CountryWar\":{\"Season\":3,\"Story\":0,\"Camp\":0,\"Guide\":0,\"GiftMask\":0,\"PositionClaimed\":false,\"PositionDay\":0,\"NpcClaimed\":false,\"FirstClaimed\":[],\"TransferUntil\":0,\"Events\":[],\"Projections\":[]},\"PkMode\":2}',1797558847,1797560213,1797560613);
/*!40000 ALTER TABLE `roleinfo` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `silentfirstpublicinfo`
--

DROP TABLE IF EXISTS `silentfirstpublicinfo`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `silentfirstpublicinfo` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ServerId` int DEFAULT NULL,
  `CommitKey` varchar(255) DEFAULT NULL,
  PRIMARY KEY (`Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `silentfirstpublicinfo`
--

LOCK TABLES `silentfirstpublicinfo` WRITE;
/*!40000 ALTER TABLE `silentfirstpublicinfo` DISABLE KEYS */;
/*!40000 ALTER TABLE `silentfirstpublicinfo` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Table structure for table `silentfirstpublicinfo_members`
--

DROP TABLE IF EXISTS `silentfirstpublicinfo_members`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `silentfirstpublicinfo_members` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Sequence` int DEFAULT NULL,
  `ItemId` int DEFAULT NULL,
  `ActorId` bigint DEFAULT NULL,
  `Name` varchar(255) DEFAULT NULL,
  `Status` int DEFAULT NULL,
  `SilentFirstPublicInfo_Id` int DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `SilentFirstPublicInfo_Id` (`SilentFirstPublicInfo_Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `silentfirstpublicinfo_members`
--

LOCK TABLES `silentfirstpublicinfo_members` WRITE;
/*!40000 ALTER TABLE `silentfirstpublicinfo_members` DISABLE KEYS */;
/*!40000 ALTER TABLE `silentfirstpublicinfo_members` ENABLE KEYS */;
UNLOCK TABLES;

--
-- Dumping events for database 'tzcq_local'
--

--
-- Dumping routines for database 'tzcq_local'
--
/*!40103 SET TIME_ZONE=@OLD_TIME_ZONE */;

/*!40101 SET SQL_MODE=@OLD_SQL_MODE */;
/*!40014 SET FOREIGN_KEY_CHECKS=@OLD_FOREIGN_KEY_CHECKS */;
/*!40014 SET UNIQUE_CHECKS=@OLD_UNIQUE_CHECKS */;
/*!40101 SET CHARACTER_SET_CLIENT=@OLD_CHARACTER_SET_CLIENT */;
/*!40101 SET CHARACTER_SET_RESULTS=@OLD_CHARACTER_SET_RESULTS */;
/*!40101 SET COLLATION_CONNECTION=@OLD_COLLATION_CONNECTION */;
/*!40111 SET SQL_NOTES=@OLD_SQL_NOTES */;

-- Dump completed on 2026-12-24 12:03:12
