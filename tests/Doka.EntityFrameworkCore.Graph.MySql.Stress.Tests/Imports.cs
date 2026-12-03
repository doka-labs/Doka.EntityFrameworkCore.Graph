global using System;
global using System.Collections.Concurrent;
global using System.Collections.Generic;
global using System.Collections.ObjectModel;
global using System.Data;
global using System.Data.Common;
global using System.Globalization;
global using System.IO;
global using System.Linq;
global using System.Linq.Expressions;
global using System.Runtime.CompilerServices;
global using System.Security.Cryptography;
global using System.Text.Json;
global using System.Threading;
global using System.Threading.Tasks;
global using Docker.DotNet;
global using Docker.DotNet.Handler.Abstractions;
global using Doka.EntityFrameworkCore.Graph;

// WHY: The linked assembly-fixture attribute is outside its file-scoped namespace.
global using Doka.EntityFrameworkCore.Graph.MySql.Tests;
global using Doka.EntityFrameworkCore.MySql;

// WHY: Linked server sources use the policy's short type name after IDE reference cleanup.
global using Doka.Graph.Testing;
global using Doka.Graph.Testing.Containers;
global using DotNet.Testcontainers.Builders;
global using DotNet.Testcontainers.Configurations;
global using DotNet.Testcontainers.Containers;
global using JetBrains.Annotations;
global using Microsoft.EntityFrameworkCore;
global using Microsoft.EntityFrameworkCore.Diagnostics;
global using Microsoft.EntityFrameworkCore.Infrastructure;
global using Microsoft.EntityFrameworkCore.Metadata;
global using Microsoft.EntityFrameworkCore.Storage;
global using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
global using Microsoft.Extensions.DependencyInjection;
global using Microsoft.Extensions.DependencyInjection.Extensions;
global using MySqlConnector;
global using Testcontainers.MariaDb;
global using Xunit;
global using Xunit.v3;
global using PortBinding = Docker.DotNet.Models.PortBinding;
